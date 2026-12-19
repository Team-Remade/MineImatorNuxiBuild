using System.Text.Json.Nodes;
using MineImatorSimplyRemade.core.math;
using JoltPhysicsSharp;
using static MineImatorSimplyRemadeNuxi.core.objs.sceneObjects.ParticlePreset;

namespace MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

public sealed record ParticlePathRegion(IReadOnlyList<MineImatorSimplyRemade.core.mdl.meshes.PathSample> Samples,
    mat4 World, bool Closed);

public sealed class ParticlePresetSimulation : IDisposable
{
    internal sealed class Emitter(ParticlePreset preset, Random random, int depth = 0)
    {
        internal readonly ParticlePreset Preset = preset;
        internal readonly Random Random = random;
        internal readonly double[] SpawnRemainders = new double[preset.Types.Length];
        internal readonly int Depth = depth;
        internal vec3 Origin;
        internal int EmissionTicks;
        internal int Count;
        internal bool Fired;
    }

    public sealed class Particle
    {
        internal Emitter Source = null!;
        internal BodyID? Body;
        public ParticlePreset Preset => Source.Preset;
        public mat4? RigidRotation;
        public int TypeIndex;
        internal TerrainDebrisCell? DebrisCell;
        public vec3 Position, Velocity, Acceleration, VelocityMultiplier;
        public vec3 Rotation, AngularVelocity, AngularAcceleration, AngularMultiplier;
        public vec3 Direction, StartColor, Color, MixColor;
        public mat4 RotationPrefix = mat4.Identity;
        public float DirectionSpeed, DirectionAcceleration, DirectionMultiplier;
        public float Scale, ScaleSpeed, Alpha, AlphaSpeed, SpriteAngle, SpriteAngleSpeed;
        public float Age, Lifetime, AnimationSpeed, MixTime;
        public int Frame, StillFrame;
        public int Ticks;
    }

    public const int SafetyLimit = 10000;
    public const float TimeStep = 1f / 60f;
    private const int MaxFollowUpDepth = 4;
    private const int MaxFollowUpEmitters = 256;
    private readonly Emitter _root;
    private readonly Random _followUpRandom;
    private readonly List<Emitter> _followUps = [];
    private readonly HashSet<string> _missingFollowUps = [];
    private readonly int _maxParticles;
    private ParticleRigidBodyWorld? _physics;
    private double _remainder;
    public List<Particle> Particles { get; } = [];
    internal bool FinishedDebris => _root.Fired && Particles.Count == 0 && _followUps.Count == 0;
    public vec3? AttractorPosition { get; set; }
    public float AttractorForce { get; set; }
    public ParticlePathRegion? PathRegion { get; set; }
    internal Func<string, ParticlePreset?>? ResolveFollowUp { get; set; }
    internal Func<IReadOnlyList<ClothTriangle>>? SceneColliders { get; set; }
    internal vec3 Gravity { get; set; } = new(0, -9.81f, 0);
    internal float DebrisScale { get; set; } = 1f;

    public ParticlePresetSimulation(ParticlePreset preset, int seed, int maxParticles = SafetyLimit)
    {
        if (maxParticles is < 1 or > SafetyLimit)
            throw new ArgumentOutOfRangeException(nameof(maxParticles));
        _maxParticles = maxParticles;
        _root = new Emitter(preset, new Random(seed));
        _followUpRandom = new Random(seed ^ 0x4F8E712B);
    }

    public void Advance(float seconds, bool emitting, vec3 origin, mat4 rotation)
    {
        if (!float.IsFinite(seconds) || seconds < 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (emitting && _root.Preset.Debris is { } debris && !_root.Fired)
        {
            if (debris.Cells.Length > _maxParticles)
                throw new InvalidDataException("The terrain debris burst exceeds the project's particle limit.");
            foreach (var cell in debris.Cells)
                Particles.Add(Spawn(_root, 0, origin, rotation, null, cell));
            _root.Count = Particles.Count;
            _root.Fired = true;
        }
        _remainder += seconds;
        const double fixedStep = 1d / 60d;
        while (_remainder + 1e-7 >= fixedStep)
        {
            Tick(emitting, origin, rotation);
            _remainder -= fixedStep;
        }
    }

    private void Tick(bool emitting, vec3 origin, mat4 rotation)
    {
        if (emitting && _root.Preset.Debris == null) Emit(_root, origin, rotation);
        for (int i = 0; i < _followUps.Count;)
        {
            Emitter emitter = _followUps[i];
            Emit(emitter, emitter.Origin, mat4.Identity);
            if (--emitter.EmissionTicks == 0) _followUps.RemoveAt(i);
            else i++;
        }

        bool rigidParticles = false;
        for (int index = Particles.Count - 1; index >= 0; index--)
        {
            Particle p = Particles[index];
            JsonObject settings = p.Preset.Settings;
            JsonObject type = p.Preset.Types[p.TypeIndex];
            vec3 emitterOrigin = p.Source == _root ? origin : p.Source.Origin;
            p.Age = ++p.Ticks / 60f;
            bool expired = Flag(settings, "destroy_at_time", true) && p.Age >= p.Lifetime;
            expired |= Animate(p, type) && Flag(settings, "destroy_at_animation_finish", true);
            if (!expired)
            {
                float nextSpeed = (p.DirectionSpeed + p.DirectionAcceleration * TimeStep) * p.DirectionMultiplier;
                if (p.Body is { } body)
                {
                    _physics!.AdjustVelocity(body, p.Acceleration * TimeStep + Attraction(p, type, emitterOrigin) +
                        p.Direction * (nextSpeed - p.DirectionSpeed), p.VelocityMultiplier,
                        p.AngularAcceleration * TimeStep, p.AngularMultiplier);
                }
                else
                {
                    p.Position += (p.Velocity + p.Direction * p.DirectionSpeed) * TimeStep;
                    p.Velocity = (p.Velocity + p.Acceleration * TimeStep) * p.VelocityMultiplier +
                        Attraction(p, type, emitterOrigin);
                    p.Rotation += p.AngularVelocity * TimeStep;
                    p.AngularVelocity = (p.AngularVelocity + p.AngularAcceleration * TimeStep) * p.AngularMultiplier;
                }
                p.DirectionSpeed = nextSpeed;
                p.Scale += p.ScaleSpeed * TimeStep;
                p.Alpha += p.AlphaSpeed * TimeStep;
                p.SpriteAngle += p.SpriteAngleSpeed * TimeStep;
                if (Flag(type, "color_mix_enabled"))
                    p.Color = p.StartColor + (p.MixColor - p.StartColor) * Math.Clamp(p.Age / p.MixTime, 0, 1);
                expired = p.Scale <= 0 || p.Alpha <= 0;
                if (p.Body == null && Collide(p, type, emitterOrigin) && Number(settings, "destroy_at_bounding_box") != 0)
                    expired = true;
            }
            if (expired) Destroy(index, type, p.Position);
            else rigidParticles |= p.Body != null;
        }

        if (!rigidParticles)
        {
            if (_physics != null && _root.Fired && !Flag(_root.Preset.Settings, "spawn_constant", true) &&
                _followUps.Count == 0)
            {
                _physics.Dispose();
                _physics = null;
            }
            return;
        }
        _physics!.SetScene(SceneColliders?.Invoke() ?? [], Gravity);
        _physics.Step();
        for (int index = Particles.Count - 1; index >= 0; index--)
        {
            Particle p = Particles[index];
            if (p.Body is not { } body) continue;
            var pose = _physics.GetPose(body);
            p.Position = pose.Position;
            p.RigidRotation = pose.Rotation;
            JsonObject type = p.Preset.Types[p.TypeIndex];
            if (Flag(type, DestroyOnContactKey) && _physics.TryGetContact(body, out vec3 point))
                Destroy(index, type, point);
        }
    }

    private vec3 Attraction(Particle particle, JsonObject type, vec3 origin)
    {
        if (particle.Source != _root || AttractorPosition is not { } target) return vec3.Zero;
        vec3 delta = target - (Flag(type, "orbit") ? particle.Position : origin);
        float force = Math.Max(0, AttractorForce);
        return new vec3(Math.Clamp(delta.x, -force, force), Math.Clamp(delta.y, -force, force),
            Math.Clamp(delta.z, -force, force)) * TimeStep;
    }

    private void Emit(Emitter emitter, vec3 origin, mat4 rotation)
    {
        JsonObject settings = emitter.Preset.Settings;
        bool constant = Flag(settings, "spawn_constant", true);
        if (!constant && emitter.Fired) return;
        bool authoredLimit = Flag(settings, "destroy_at_amount");
        int limit = authoredLimit
            ? (int)Math.Clamp(Number(settings, "destroy_at_amount_val", 200), 1, _maxParticles)
            : _maxParticles;
        for (int type = 0; type < emitter.Preset.Types.Length; type++)
        {
            double count = Math.Max(0, Number(settings, "spawn_amount")) *
                Math.Max(0, Number(emitter.Preset.Types[type], "spawn_rate", 1));
            if (constant)
            {
                // Mine-imator's continuous amount is particles per minute, not per second.
                emitter.SpawnRemainders[type] += count / 3600d;
                count = Math.Floor(emitter.SpawnRemainders[type] + 1e-8);
                emitter.SpawnRemainders[type] -= count;
            }
            int amount = (int)Math.Min(count, _maxParticles);
            for (int index = 0; index < amount; index++)
            {
                if (emitter.Count >= limit && authoredLimit)
                    Remove(Particles.FindIndex(p => p.Source == emitter));
                if (Particles.Count >= _maxParticles)
                {
                    if (emitter != _root) break;
                    Remove(0);
                }
                Particles.Add(Spawn(emitter, type, origin, rotation, constant ? null : (float)index / amount));
                emitter.Count++;
            }
        }
        emitter.Fired = true;
    }

    private void Destroy(int index, JsonObject type, vec3 origin)
    {
        int depth = Particles[index].Source.Depth;
        Remove(index);
        if (depth >= MaxFollowUpDepth || _followUps.Count >= Math.Min(MaxFollowUpEmitters, _maxParticles) ||
            ResolveFollowUp == null) return;
        string target = Text(type, DeathSpawnerKey);
        if (target.Length == 0) return;
        if (ResolveFollowUp(target) is not { Debris: null } preset)
        {
            if (_missingFollowUps.Add(target))
                Console.Error.WriteLine($"Particle follow-up spawner '{target}' is missing or has no preset.");
            return;
        }
        bool constant = Flag(preset.Settings, "spawn_constant", true);
        _followUps.Add(new Emitter(preset, new Random(_followUpRandom.Next()), depth + 1)
        {
            Origin = origin,
            EmissionTicks = constant ? (int)MathF.Round(Number(type, DeathDurationKey, 1) * 60) : 1
        });
    }

    private void Remove(int index)
    {
        Particle p = Particles[index];
        if (p.Body is { } body) _physics!.Remove(body);
        p.Source.Count--;
        Particles.RemoveAt(index);
    }

    private Particle Spawn(Emitter emitter, int typeIndex, vec3 origin, mat4 rotation, float? burstFraction,
        TerrainDebrisCell? cell = null)
    {
        JsonObject type = emitter.Preset.Types[typeIndex];
        JsonObject settings = emitter.Preset.Settings;
        Random random = emitter.Random;
        vec3 angle = SampleVector(type, "angle", "angle_extend", random);
        mat4 directionRotation = DegreesRotation(angle);
        vec3 direction = (rotation * directionRotation * new vec4(0, 1, 0, 0)).xyz.Normalized;
        var p = new Particle
        {
            Source = emitter,
            TypeIndex = typeIndex,
            Position = origin + (Flag(settings, "spawn_region_use") && Flag(type, "spawn_region", true) &&
                (emitter == _root || Text(settings, "spawn_region_type") != "path")
                ? SpawnOffset(settings, random) : vec3.Zero),
            Velocity = SampleVector(type, "spd", "spd_extend", random) / 16f,
            Acceleration = SampleVector(type, "spd_add", "spd_extend", random) * (60f / 16f),
            VelocityMultiplier = Multiplier(SampleVector(type, "spd_mul", "spd_extend", random, 1)),
            Rotation = SampleVector(type, "rot", "rot_extend", random),
            RotationPrefix = Flag(type, "rot_spawner_angle") ? rotation : mat4.Identity,
            AngularVelocity = SampleVector(type, "rot_spd", "rot_spd_extend", random),
            AngularAcceleration = SampleVector(type, "rot_spd_add", "rot_spd_extend", random) * 60f,
            AngularMultiplier = Multiplier(SampleVector(type, "rot_spd_mul", "rot_spd_extend", random, 1)),
            Direction = direction,
            DirectionSpeed = Sample(type, "angle_speed", random) / 16f,
            DirectionAcceleration = Sample(type, "angle_speed_add", random) * (60f / 16f),
            DirectionMultiplier = Multiplier(Sample(type, "angle_speed_mul", random, 1)),
            Scale = Sample(type, "scale", random, 1),
            ScaleSpeed = Sample(type, "scale_add", random),
            Alpha = Sample(type, "alpha", random, 1),
            AlphaSpeed = Sample(type, "alpha_add", random),
            SpriteAngle = Sample(type, "sprite_angle", random),
            SpriteAngleSpeed = Sample(type, "sprite_angle_add", random),
            Lifetime = Math.Max(TimeStep, Sample(settings, "destroy_at_time_seconds", random, 10)),
            AnimationSpeed = Math.Max(0, Sample(type, "sprite_animation_speed", random, 5)),
            StartColor = SampleColor(type, "color", random),
            MixColor = SampleColor(type, "color_mix", random),
            MixTime = Math.Max(TimeStep, Sample(type, "color_mix_time", random, 3))
        };
        if (emitter == _root && Flag(settings, "spawn_region_use") && Flag(type, "spawn_region", true) &&
            Text(settings, "spawn_region_type") == "path" && PathRegion is { } region)
            p.Position = PathPoint(settings, random, region, burstFraction);
        p.Color = p.StartColor;
        if (cell != null)
        {
            var debris = emitter.Preset.Debris!;
            vec3 outward = cell.Center - debris.Center;
            outward.y = 0;
            if (outward.Length > 0) outward = outward.Normalized;
            p.DebrisCell = cell;
            p.Position = origin + (rotation * new vec4(cell.Center * DebrisScale, 0)).xyz;
            p.Velocity += (rotation * new vec4(outward + vec3.UnitY * (0.6f + random.NextSingle() * 0.4f), 0)).xyz *
                debris.Speed;
            p.RotationPrefix = rotation;
            p.AngularVelocity += new vec3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f,
                random.NextSingle() - 0.5f) * debris.Speed * 20f;
            p.Scale *= DebrisScale;
        }
        if (Text(type, "temp_type", "template") == "template")
        {
            int frames = Sprite(Text(type, "sprite_template", "generic")).Frames;
            p.StillFrame = Flag(type, "sprite_template_random_frame") ? random.Next(frames) : 0;
        }
        if (Flag(type, RigidBodyKey) && p.Scale > 0 && p.Alpha > 0)
        {
            _physics ??= new ParticleRigidBodyWorld(_maxParticles);
            bool box = cell != null || Text(type, "temp_type", "template") == "templateobj";
            float size = box ? 1f : Sprite(Text(type, "sprite_template", "generic")).Size;
            p.Body = _physics.AddParticle(p.Position, p.RotationPrefix * DegreesRotation(p.Rotation),
                p.Velocity + p.Direction * p.DirectionSpeed, p.AngularVelocity,
                p.Scale * size, box, 0.4f, Number(type, RestitutionKey, 0.35f));
        }
        return p;
    }

    private static vec3 PathPoint(JsonObject settings, Random random, ParticlePathRegion region, float? burstFraction)
    {
        float length = region.Samples[^1].Distance;
        float fraction = burstFraction ?? random.NextSingle();
        var sample = MineImatorSimplyRemade.core.mdl.meshes.PathGeometry.AtDistance(
            region.Samples, fraction * length, region.Closed);
        float angle = random.NextSingle() * MathF.Tau;
        vec3 tangent = sample.Tangent;
        vec3 normal = sample.Normal;
        // Rotate the normal around the tangent (Rodrigues).
        vec3 radial = normal * MathF.Cos(angle) + vec3.Cross(tangent, normal) * MathF.Sin(angle) +
            tangent * vec3.Dot(tangent, normal) * (1f - MathF.Cos(angle));
        float radius = Math.Max(0, Number(settings, "spawn_region_path_radius", 8)) / 16f;
        vec3 local = sample.Position + radial * radius;
        return (region.World * new vec4(local, 1)).xyz;
    }

    public static mat4 DegreesRotation(vec3 degrees) => mat4.RotateY(degrees.y * MathF.PI / 180f) *
        mat4.RotateX(degrees.x * MathF.PI / 180f) * mat4.RotateZ(degrees.z * MathF.PI / 180f);

    private static float Multiplier(float value) => MathF.Pow(Math.Max(0, value), 1f / 32f);
    private static vec3 Multiplier(vec3 value) =>
        new(Multiplier(value.x), Multiplier(value.y), Multiplier(value.z));

    private static vec3 SpawnOffset(JsonObject settings, Random random)
    {
        string region = Text(settings, "spawn_region_type", "box");
        if (region == "sphere")
        {
            vec3 point;
            do
                point = new vec3(Range(-1, 1, random), Range(-1, 1, random), Range(-1, 1, random));
            while (point.LengthSqr > 1);
            return point * Math.Max(0, Number(settings, "spawn_region_sphere_radius")) / 16f;
        }
        vec3 size = RegionSize(settings);
        return new vec3(Range(-size.x, size.x, random), Range(-size.y, size.y, random),
            Range(-size.z, size.z, random)) / 32f;
    }

    private static vec3 RegionSize(JsonObject settings) => Text(settings, "spawn_region_type", "box") == "cube"
        ? new vec3(Math.Max(0, Number(settings, "spawn_region_cube_size")))
        : Vector(settings, "spawn_region_box_size");

    private static bool Animate(Particle p, JsonObject type)
    {
        if (Text(type, "temp_type", "template") != "template") return false;
        int frames = Sprite(Text(type, "sprite_template", "generic")).Frames;
        if (Flag(type, "sprite_template_still_frame") || frames == 1)
        {
            p.Frame = p.StillFrame;
            return false;
        }
        float progress = p.Age * p.AnimationSpeed / (frames - 1);
        int onEnd = (int)Number(type, "sprite_animation_onend");
        bool finished = progress >= 1 && onEnd == 0;
        progress = onEnd switch
        {
            1 => progress % 1,
            2 => 1 - MathF.Abs(progress % 2 - 1),
            _ => Math.Min(1, progress)
        };
        if (Flag(type, "sprite_template_reverse")) progress = 1 - progress;
        p.Frame = Math.Clamp((int)MathF.Round(progress * (frames - 1)), 0, frames - 1);
        return finished;
    }

    private static bool Collide(Particle p, JsonObject type, vec3 origin)
    {
        JsonObject settings = p.Preset.Settings;
        string bounds = Text(settings, "bounding_box_type", "none");
        if (bounds == "none" || !Flag(type, "bounding_box", true)) return false;
        vec3 normal = vec3.Zero;
        bool hit = false;
        if (bounds == "ground")
        {
            float ground = Number(settings, "bounding_box_ground_z") / 16f;
            if (p.Position.y < ground)
            {
                p.Position.y = ground;
                normal = vec3.UnitY;
                hit = true;
            }
        }
        else if (bounds == "spawn" && !Flag(settings, "spawn_region_use"))
            return false;
        else if (bounds == "spawn" && Text(settings, "spawn_region_type") == "sphere")
        {
            float radius = Math.Max(0, Number(settings, "spawn_region_sphere_radius")) / 16f;
            vec3 offset = p.Position - origin;
            if (offset.Length > radius)
            {
                normal = -offset.Normalized;
                p.Position = origin - normal * radius;
                hit = true;
            }
        }
        else
        {
            vec3 min = bounds == "spawn" ? origin - RegionSize(settings) / 32f :
                Vector(settings, "bounding_box_custom_start") / 16f +
                (Flag(settings, "bounding_box_relative") ? origin : vec3.Zero);
            vec3 max = bounds == "spawn" ? origin + RegionSize(settings) / 32f :
                Vector(settings, "bounding_box_custom_end") / 16f +
                (Flag(settings, "bounding_box_relative") ? origin : vec3.Zero);
            for (int axis = 0; axis < 3; axis++)
            {
                float lower = Math.Min(min[axis], max[axis]), upper = Math.Max(min[axis], max[axis]);
                if (p.Position[axis] < lower || p.Position[axis] > upper)
                {
                    normal[axis] = p.Position[axis] < lower ? 1 : -1;
                    p.Position[axis] = Math.Clamp(p.Position[axis], lower, upper);
                    hit = true;
                }
            }
        }
        if (hit && Flag(type, "bounce", true))
        {
            normal = normal.Normalized;
            float factor = Math.Max(0, Number(type, "bounce_factor", 0.5f));
            p.Velocity -= (1 + factor) * vec3.Dot(p.Velocity, normal) * normal;
            p.Direction -= 2 * vec3.Dot(p.Direction, normal) * normal;
            p.DirectionSpeed *= factor;
            p.AngularVelocity *= -0.5f;
        }
        return hit;
    }

    public void Dispose()
    {
        _physics?.Dispose();
        _physics = null;
        Particles.Clear();
        _followUps.Clear();
    }
}
