using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.math;
using JoltPhysicsSharp;

namespace MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal sealed class ParticleRigidBodyWorld : IDisposable
{
    private static readonly ObjectLayer SceneLayer = ObjectLayerPairFilterMask.GetObjectLayer(1, 2);
    private static readonly ObjectLayer ParticleLayer = ObjectLayerPairFilterMask.GetObjectLayer(2, 1);
    private readonly ObjectLayerPairFilterMask _pairFilter;
    private readonly BroadPhaseLayerInterfaceMask _broadPhase;
    private readonly ObjectVsBroadPhaseLayerFilterMask _objectVsBroadPhase;
    private readonly PhysicsSystem _system;
    private readonly JobSystemThreadPool _jobs;
    private readonly TempAllocator _tempAllocator;
    private readonly BodyInterface _bodies;
    private readonly ConcurrentDictionary<BodyID, Vector3> _contacts = new();
    private IReadOnlyList<ClothTriangle> _colliders = [];
    private BodyID? _scene;

    public ParticleRigidBodyWorld(int capacity)
    {
        RigidBodySimulation.EnsureInitialized();
        _jobs = new JobSystemThreadPool(new JobSystemThreadPoolConfig { numThreads = 1 });
        try
        {
            _tempAllocator = TempAllocator.CreateMalloc();
            _pairFilter = new ObjectLayerPairFilterMask();
            _broadPhase = new BroadPhaseLayerInterfaceMask(1);
            _broadPhase.ConfigureLayer(new BroadPhaseLayer(0), 3, 0);
            _objectVsBroadPhase = new ObjectVsBroadPhaseLayerFilterMask(_broadPhase);
            _system = new PhysicsSystem(new PhysicsSystemSettings
            {
                MaxBodies = capacity + 1,
                MaxBodyPairs = Math.Max(64, capacity * 2),
                MaxContactConstraints = Math.Max(64, capacity * 4),
                ObjectLayerPairFilter = _pairFilter,
                BroadPhaseLayerInterface = _broadPhase,
                ObjectVsBroadPhaseLayerFilter = _objectVsBroadPhase
            });
        }
        catch
        {
            _tempAllocator?.Dispose();
            _jobs.Dispose();
            throw;
        }
        _bodies = _system.BodyInterface;
        _system.OnContactAdded += RecordContact;
    }

    public void SetScene(IReadOnlyList<ClothTriangle> colliders, vec3 gravity)
    {
        _system.Gravity = RequireFinite(ToVector(gravity));
        if (ReferenceEquals(colliders, _colliders)) return;
        if (colliders.SequenceEqual(_colliders))
        {
            _colliders = colliders;
            return;
        }
        if (_scene is { } old) Remove(old);
        _scene = null;
        _colliders = [];

        var triangles = new List<Triangle>(colliders.Count * 2);
        foreach (var (a, b, c) in colliders)
        {
            if (vec3.Cross(b - a, c - a).LengthSqr <= 1e-14f) continue;
            triangles.Add(new Triangle(ToVector(a), ToVector(b), ToVector(c)));
            triangles.Add(new Triangle(ToVector(c), ToVector(b), ToVector(a)));
        }
        if (triangles.Count != 0)
        {
            using var settings = new MeshShapeSettings(CollectionsMarshal.AsSpan(triangles));
            using var shape = settings.Create() ??
                throw new InvalidDataException("Jolt could not build the particle scene collision mesh.");
            using var creation = new BodyCreationSettings(shape, Vector3.Zero, Quaternion.Identity,
                MotionType.Static, SceneLayer) { Friction = 1, Restitution = 0 };
            _scene = Add(creation, Activation.DontActivate);
        }
        _colliders = colliders;
    }

    public BodyID AddParticle(vec3 position, mat4 rotation, vec3 velocity, vec3 angularDegrees,
        float size, bool box, float friction, float restitution)
    {
        if (!float.IsFinite(size) || !RigidBodySimulation.Finite(rotation))
            throw new InvalidDataException("Particle rigid body size and rotation must be finite.");
        float half = Math.Clamp(size * 0.5f, 0.001f, 1000f);
        using Shape shape = box ? new BoxShape(new Vector3(half), half * 0.1f) : new SphereShape(half);
        using var creation = new BodyCreationSettings(shape, RequireFinite(ToVector(position)),
            RigidBodySimulation.RotationOf(rotation), MotionType.Dynamic, ParticleLayer)
        {
            LinearVelocity = RequireFinite(ToVector(velocity)),
            AngularVelocity = RequireFinite(ToVector(angularDegrees)) * (MathF.PI / 180f),
            LinearDamping = 0,
            AngularDamping = 0,
            Friction = friction,
            Restitution = restitution,
            AllowSleeping = false,
            MotionQuality = MotionQuality.LinearCast
        };
        return Add(creation, Activation.Activate);
    }

    public void AdjustVelocity(BodyID id, vec3 delta, vec3 multiplier, vec3 angularDelta, vec3 angularMultiplier)
    {
        _bodies.GetLinearAndAngularVelocity(id, out Vector3 velocity, out Vector3 angular);
        velocity = (velocity + ToVector(delta)) * ToVector(multiplier);
        angular = (angular + ToVector(angularDelta) * (MathF.PI / 180f)) * ToVector(angularMultiplier);
        _bodies.SetLinearAndAngularVelocity(id, RequireFinite(velocity), RequireFinite(angular));
    }

    public void Step()
    {
        _contacts.Clear();
        var error = _system.Update(ParticlePresetSimulation.TimeStep, 1, _tempAllocator, _jobs);
        if (error != PhysicsUpdateError.None)
            throw new InvalidOperationException($"Particle rigid body step failed: {error}.");
    }

    public (vec3 Position, mat4 Rotation) GetPose(BodyID id)
    {
        Vector3 position = _bodies.GetPosition(id);
        return (FromVector(position), RigidBodySimulation.Compose(Vector3.Zero, _bodies.GetRotation(id)));
    }

    public bool TryGetContact(BodyID id, out vec3 point)
    {
        bool hit = _contacts.TryGetValue(id, out Vector3 position);
        point = FromVector(position);
        return hit;
    }

    private void RecordContact(PhysicsSystem system, in Body first, in Body second,
        in ContactManifold manifold, ref ContactSettings settings)
    {
        if (manifold.PointCount == 0) return;
        if (first.IsStatic)
            _contacts.TryAdd(second.ID, manifold.GetWorldSpaceContactPointOn1(0));
        else if (second.IsStatic)
            _contacts.TryAdd(first.ID, manifold.GetWorldSpaceContactPointOn2(0));
    }

    private BodyID Add(BodyCreationSettings creation, Activation activation)
    {
        var body = _bodies.CreateBody(creation) ??
            throw new InvalidOperationException("Jolt could not create a particle collision body.");
        _bodies.AddBody(body.ID, activation);
        return body.ID;
    }

    public void Remove(BodyID id) => _bodies.RemoveAndDestroyBody(id);

    public void Dispose()
    {
        _system.Dispose();
        _jobs.Dispose();
        _tempAllocator.Dispose();
    }

    private static Vector3 ToVector(vec3 value) => new(value.x, value.y, value.z);
    private static vec3 FromVector(Vector3 value) => new(value.X, value.Y, value.Z);

    private static Vector3 RequireFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) ? value :
            throw new InvalidDataException("Particle rigid body position, velocity and gravity must be finite.");
}
