using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.window;
using Veldrid.Sdl2;

internal static partial class Program
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SdlPushEventDelegate(ref SDL_Event ev);

    private static void SdlInputTests()
    {
        using var window = new InputTestWindow();
        window.Render();

        SdlPushEventDelegate pushEvent = Sdl2Native.LoadFunction<SdlPushEventDelegate>("SDL_PushEvent");
        IntPtr windowHandle = window.WindowHandle.SdlWindowHandle;
        uint windowId = SdlPlatform.GetWindowId(windowHandle);
        Equal(new IntPtr(windowId), window.MainViewportPlatformHandle,
            "ImGui main viewport is registered to the SDL window");
        Equal(windowHandle, SdlPlatform.GetWindowFromPlatformHandle(window.MainViewportPlatformHandle),
            "ImGui viewport platform handle resolves to its SDL window");
        Equal(IntPtr.Zero, SdlPlatform.GetWindowFromPlatformHandle(IntPtr.Zero),
            "zero ImGui platform handle does not resolve to a window");
        Equal(IntPtr.Zero, SdlPlatform.GetWindowFromPlatformHandle(new IntPtr((long)uint.MaxValue)),
            "retired SDL window ID does not resolve to a window");
        SdlPlatform.SetWindowInputFocus(windowHandle);
        Sdl2Native.SDL_WarpMouseInWindow(windowHandle, 80, 45);
        SdlPlatform.PumpEvents();
        Check(SdlPlatform.HasInputFocus(windowHandle), "SDL test window has input focus");
        PushMouseMotion(pushEvent, windowId, 80, 45);
        SdlPlatform.PumpEvents();
        Check(window.MouseMotionEventCount >= 1, "SDL motion reaches the window handler");
        window.Render();
        Equal(window.MainViewportPosition + new Vector2(80, 45), window.MousePosition,
            "ImGui receives the SDL mouse position in viewport coordinates");
        Check(window.ButtonHovered, "The test pointer is over the ImGui button before clicking");
        window.ResetMouseEventCounts();

        PushMouseButton(pushEvent, windowId, 80, 45, down: true);
        SdlPlatform.PumpEvents();
        Equal(1, window.MouseDownEventCount, "SDL dispatches the mouse press");
        Equal(SDL_MouseButton.Left, window.LastMouseDownButton, "SDL press carries the left-button ID");
        window.Render();

        Equal(windowId, window.LastMouseDownWindowId, "SDL press carries the window's ID");
        Check(window.MouseDown, "ImGui receives the SDL button press");
        Check(window.MouseClicked, "ImGui sees the SDL mouse-down transition");
        Check(window.ButtonHovered, "The test pointer is over the ImGui button");
        Check(window.ButtonActive, "The SDL press activates the ImGui button");
        Equal(0, window.Activations, "Button does not activate before release");

        PushMouseButton(pushEvent, windowId, 80, 45, down: false);
        SdlPlatform.PumpEvents();
        Equal(1, window.MouseUpEventCount, "SDL dispatches the physical mouse release");
        window.Render();
        Check(window.MouseReleased, "ImGui receives the SDL button release");
        Check(window.ButtonHovered, "The test pointer remains over the ImGui button");
        Equal(1, window.Activations, "SDL release activates the ImGui button");

        var input = new MineImatorSimplyRemade.core.Input();
        var camera = new MineImatorSimplyRemade.core.Camera();
        input.ProcessFreeFlyInput(camera, windowHandle, Vector2.Zero, new Vector2(320, 200), new Vector2(80, 45),
            true, false, false, false, false, false, false, false, false, false, false, 0, 1f / 60, true);
        Check(input.IsFreeFlyActive, "valid SDL window starts free-fly capture");
        input.ProcessFreeFlyInput(camera, IntPtr.Zero, Vector2.Zero, new Vector2(320, 200), new Vector2(80, 45),
            false, false, false, false, false, false, false, false, false, false, false, 0, 1f / 60, true);
        Check(!input.IsFreeFlyActive, "missing SDL window releases free-fly capture");
    }

    private static void PushMouseMotion(SdlPushEventDelegate pushEvent, uint windowId, int x, int y)
    {
        SDL_Event ev = default;
        Unsafe.As<SDL_Event, SDL_MouseMotionEvent>(ref ev) = new SDL_MouseMotionEvent
        {
            type = SDL_EventType.MouseMotion,
            windowID = windowId,
            x = x,
            y = y
        };
        Equal(1, pushEvent(ref ev), "SDL accepted mouse motion event");
    }

    private static void PushMouseButton(SdlPushEventDelegate pushEvent, uint windowId, int x, int y, bool down)
    {
        SDL_Event ev = default;
        Unsafe.As<SDL_Event, SDL_MouseButtonEvent>(ref ev) = new SDL_MouseButtonEvent
        {
            type = down ? SDL_EventType.MouseButtonDown : SDL_EventType.MouseButtonUp,
            windowID = windowId,
            button = SDL_MouseButton.Left,
            state = down ? (byte)1 : (byte)0,
            clicks = 1,
            x = x,
            y = y
        };
        Equal(1, pushEvent(ref ev), $"SDL accepted mouse button {(down ? "press" : "release")} event");
    }

    private sealed class InputTestWindow : Window
    {
        public int Activations { get; private set; }
        public int MouseMotionEventCount { get; private set; }
        public int MouseDownEventCount { get; private set; }
        public int MouseUpEventCount { get; private set; }
        public uint LastMouseDownWindowId { get; private set; }
        public SDL_MouseButton LastMouseDownButton { get; private set; }
        public unsafe IntPtr MainViewportPlatformHandle => (IntPtr)ImGui.GetMainViewport().PlatformHandle;
        public Vector2 MainViewportPosition { get; private set; }
        public Vector2 MousePosition { get; private set; }
        public bool MouseDown { get; private set; }
        public bool MouseClicked { get; private set; }
        public bool MouseReleased { get; private set; }
        public bool ButtonHovered { get; private set; }
        public bool ButtonActive { get; private set; }

        public void ResetMouseEventCounts()
        {
            MouseMotionEventCount = 0;
            MouseDownEventCount = 0;
            MouseUpEventCount = 0;
        }

        public InputTestWindow() : base(320, 200, "SDL input regression", visible: true, resizable: false)
        {
            SetGL(GlContext.CreateGL());
            SetupImgui(null);
            Show();
        }

        protected override void RenderUi()
        {
            MainViewportPosition = ImGui.GetMainViewport().Pos;
            MousePosition = ImGui.GetIO().MousePos;
            MouseDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
            MouseClicked = ImGui.IsMouseClicked(ImGuiMouseButton.Left);
            MouseReleased = ImGui.IsMouseReleased(ImGuiMouseButton.Left);
            ImGui.SetNextWindowPos(MainViewportPosition + new Vector2(10, 10), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(240, 130), ImGuiCond.Always);
            ImGui.Begin("SDL input test", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove |
                                                ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings);
            if (ImGui.Button("Click target", new Vector2(150, 55))) Activations++;
            ButtonHovered = ImGui.IsItemHovered();
            ButtonActive = ImGui.IsItemActive();
            ImGui.End();
        }

        protected override void OnSdlEvent(SDL_Event ev)
        {
            if (ev.type == SDL_EventType.MouseMotion) MouseMotionEventCount++;
            if (ev.type == SDL_EventType.MouseButtonDown) MouseDownEventCount++;
            if (ev.type == SDL_EventType.MouseButtonUp) MouseUpEventCount++;
            if (ev.type == SDL_EventType.MouseButtonDown)
            {
                LastMouseDownWindowId = Unsafe.As<SDL_Event, SDL_MouseButtonEvent>(ref ev).windowID;
                LastMouseDownButton = Unsafe.As<SDL_Event, SDL_MouseButtonEvent>(ref ev).button;
            }
        }
    }
}