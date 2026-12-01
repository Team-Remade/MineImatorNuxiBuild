namespace MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

public readonly record struct SimulationBakeRange(int StartFrame, int? EndFrame)
{
    public (int Start, int End) Resolve(int lastFrame)
    {
        int end = Math.Clamp(EndFrame ?? lastFrame, 0, lastFrame);
        return (Math.Clamp(StartFrame, 0, end), end);
    }

    internal static int SampleIndex(int frame, int start, int count) => Math.Clamp(frame - start, 0, count - 1);
}
