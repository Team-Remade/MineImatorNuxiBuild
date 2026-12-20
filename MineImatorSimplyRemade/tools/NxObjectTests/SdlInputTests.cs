using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using Veldrid.Sdl2;

internal static partial class Program
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SdlPushEventDelegate(ref SDL_Event ev);

    [StructLayout(LayoutKind.Sequential)]
    private struct SdlVersion
    {
        public byte Major;
        public byte Minor;
        public byte Patch;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SdlGetVersionDelegate(out SdlVersion version);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, uint valueSize);

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct SdlPreciseMouseWheelFields
    {
        [FieldOffset(28)] public float X;
        [FieldOffset(32)] public float Y;
    }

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
        if (OperatingSystem.IsWindows())
        {
            IntPtr nativeHandle = SdlPlatform.GetNativeHandle(windowHandle);
            Check(nativeHandle != IntPtr.Zero, "SDL exposes the native Windows window handle");
            int result = DwmGetWindowAttribute(nativeHandle, 20, out int darkMode, sizeof(int));
            if (result != 0 || darkMode != 1)
                result = DwmGetWindowAttribute(nativeHandle, 19, out darkMode, sizeof(int));
            Equal(0, result, "DWM exposes the supported immersive dark-mode title-bar attribute");
            Equal(1, darkMode, "SDL-created window has immersive dark mode enabled");
        }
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

        Sdl2Native.SDL_WarpMouseInWindow(windowHandle, 80, 140);
        SdlPlatform.PumpEvents();
        window.Render();
        window.Render();
        Check(window.ScrollPanelHovered,
            $"The test pointer {window.MousePosition} is over the ImGui scroll panel at {window.ScrollPanelPosition} size {window.ScrollPanelSize}");
        Check(window.ScrollPanelMaxY > 0, "The ImGui scroll panel has scrollable content");
        Equal(0f, window.ScrollPanelY, "The test scroll panel starts at its top");

        SdlVersion sdlVersion = GetSdlVersion();
        Console.WriteLine($"SDL runtime {sdlVersion.Major}.{sdlVersion.Minor}.{sdlVersion.Patch}");
        if (sdlVersion.Major < 2 || sdlVersion.Major == 2 &&
            (sdlVersion.Minor == 0 && sdlVersion.Patch < 18))
        {
            PushIntegerMouseWheel(pushEvent, windowId, 1, -2);
            SdlPlatform.PumpEvents();
            Equal(1, window.MouseWheelEventCount, "SDL dispatches the legacy mouse wheel event");
            Equal(1, window.LastMouseWheelX, "SDL event preserves its legacy horizontal wheel delta");
            Equal(-2, window.LastMouseWheelY, "SDL event preserves its legacy vertical wheel delta");
            window.Render();
            Equal(-2f, window.MouseWheel, "ImGui receives the legacy integer vertical wheel delta");
            Equal(-1f, window.MouseWheelH, "ImGui receives the legacy integer horizontal wheel delta");
            window.Render();
            Check(window.ScrollPanelY > 0,
                $"Legacy SDL wheel input scrolls the hovered panel (scroll {window.ScrollPanelY}/{window.ScrollPanelMaxY})");
        }
        else
        {
            PushMouseWheel(pushEvent, windowId, 1, -2, 0.5f, -1.25f);
            SdlPlatform.PumpEvents();
            Equal(1, window.MouseWheelEventCount, "SDL dispatches the mouse wheel event");
            Equal(1, window.LastMouseWheelX, "SDL event preserves its horizontal wheel delta");
            Equal(-2, window.LastMouseWheelY, "SDL event preserves its vertical wheel delta");
            window.Render();
            Equal(-1.25f, window.MouseWheel, "ImGui receives the precise vertical SDL wheel delta");
            Equal(-0.5f, window.MouseWheelH, "ImGui receives the precise horizontal SDL wheel delta");
            window.Render();
            Check(window.ScrollPanelY > 0,
                $"SDL wheel input scrolls the hovered ImGui panel (hovered {window.ScrollPanelHovered}, pointer {window.MousePosition}, scroll {window.ScrollPanelY}/{window.ScrollPanelMaxY})");
        }

        TestPropertyValueDragCapture(window, pushEvent, windowId);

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
        => PushMouseMotion(pushEvent, windowId, x, y, 0, 0);

    private static void PushMouseMotion(SdlPushEventDelegate pushEvent, uint windowId, int x, int y, int xrel, int yrel)
    {
        SDL_Event ev = default;
        Unsafe.As<SDL_Event, SDL_MouseMotionEvent>(ref ev) = new SDL_MouseMotionEvent
        {
            type = SDL_EventType.MouseMotion,
            windowID = windowId,
            x = x,
            y = y,
            xrel = xrel,
            yrel = yrel
        };
        Equal(1, pushEvent(ref ev), "SDL accepted mouse motion event");
    }

    private static void TestPropertyValueDragCapture(InputTestWindow window, SdlPushEventDelegate pushEvent, uint windowId)
    {
        Vector2 viewportPosition = window.MainViewportPosition;
        Vector2 dragLocalPosition = window.PropertyDragPosition - viewportPosition;
        int x = (int)dragLocalPosition.X;
        int y = (int)dragLocalPosition.Y;
        IntPtr handle = window.WindowHandle.SdlWindowHandle;

        SdlPlatform.WarpMouseInWindow(handle, x, y);
        PushMouseMotion(pushEvent, windowId, x, y);
        SdlPlatform.PumpEvents();
        window.Render();
        Check(window.PropertyDragHovered, "The test pointer is over the wrapped property drag");
        float initialValue = window.PropertyValue;

        PushMouseButton(pushEvent, windowId, x, y, down: true);
        SdlPlatform.PumpEvents();
        window.Render();
        Check(window.PropertyDragActive, "A property drag becomes active on mouse-down");
        Check(!window.PropertyValueMouseCaptured, "A click does not capture the pointer before dragging");

        PushMouseMotion(pushEvent, windowId, x + 12, y, 12, 0);
        SdlPlatform.PumpEvents();
        window.Render();
        Check(window.PropertyValueMouseCaptured, "Dragging a property value captures the pointer");
        Check(window.PropertyValue > initialValue, "The initial motion still adjusts the property value");

        float beforeEdgeMotion = window.PropertyValue;
        PushMouseMotion(pushEvent, windowId, x + 500, y, 400, 0);
        SdlPlatform.PumpEvents();
        window.Render();
        Check(window.PropertyValueMouseCaptured, "The pointer remains captured during the drag");
        Check(window.PropertyValue > beforeEdgeMotion, "Relative motion continues adjusting the property beyond the window edge");

        PushMouseButton(pushEvent, windowId, x + 500, y, down: false);
        SdlPlatform.PumpEvents();
        window.Render();
        Check(!window.PropertyValueMouseCaptured, "Releasing the mouse ends property drag capture");
        SdlPlatform.PumpEvents();
        window.Render();
        Equal(viewportPosition + new Vector2(x, y), window.MousePosition,
            "Property drag release restores the cursor to its original position");

        Vector2 inputLocalPosition = window.TypedInputPosition - viewportPosition;
        x = (int)inputLocalPosition.X;
        y = (int)inputLocalPosition.Y;
        SdlPlatform.WarpMouseInWindow(handle, x, y);
        PushMouseMotion(pushEvent, windowId, x, y);
        SdlPlatform.PumpEvents();
        window.Render();
        PushMouseButton(pushEvent, windowId, x, y, down: true);
        SdlPlatform.PumpEvents();
        window.Render();
        Check(window.TypedInputActive, "The typed property field accepts focus");
        Check(!window.PropertyValueMouseCaptured, "Typing into a property does not capture the pointer");
        PushMouseButton(pushEvent, windowId, x, y, down: false);
        SdlPlatform.PumpEvents();
        window.Render();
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

    private static void PushMouseWheel(SdlPushEventDelegate pushEvent, uint windowId, int x, int y,
        float preciseX, float preciseY)
    {
        SDL_Event ev = default;
        Unsafe.As<SDL_Event, SDL_MouseWheelEvent>(ref ev) = new SDL_MouseWheelEvent
        {
            type = SDL_EventType.MouseWheel,
            windowID = windowId,
            x = x,
            y = y
        };
        ref SdlPreciseMouseWheelFields precise = ref Unsafe.As<SDL_Event, SdlPreciseMouseWheelFields>(ref ev);
        precise.X = preciseX;
        precise.Y = preciseY;
        Equal(1, pushEvent(ref ev), "SDL accepted mouse wheel event");
    }

    private static void PushIntegerMouseWheel(SdlPushEventDelegate pushEvent, uint windowId, int x, int y)
    {
        SDL_Event ev = default;
        Unsafe.As<SDL_Event, SDL_MouseWheelEvent>(ref ev) = new SDL_MouseWheelEvent
        {
            type = SDL_EventType.MouseWheel,
            windowID = windowId,
            x = x,
            y = y
        };
        Equal(1, pushEvent(ref ev), "SDL accepted legacy integer mouse wheel event");
    }

    private static SdlVersion GetSdlVersion()
    {
        SdlGetVersionDelegate getVersion = Sdl2Native.LoadFunction<SdlGetVersionDelegate>("SDL_GetVersion");
        getVersion(out SdlVersion version);
        return version;
    }

    private sealed class InputTestWindow : Window
    {
        public int Activations { get; private set; }
        public int MouseMotionEventCount { get; private set; }
        public int MouseDownEventCount { get; private set; }
        public int MouseUpEventCount { get; private set; }
        public int MouseWheelEventCount { get; private set; }
        public int LastMouseWheelX { get; private set; }
        public int LastMouseWheelY { get; private set; }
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
        public float MouseWheel { get; private set; }
        public float MouseWheelH { get; private set; }
        public float ScrollPanelY { get; private set; }
        public float ScrollPanelMaxY { get; private set; }
        public bool ScrollPanelHovered { get; private set; }
        public Vector2 ScrollPanelPosition { get; private set; }
        public Vector2 ScrollPanelSize { get; private set; }
        public float PropertyValue { get; private set; } = 1f;
        public Vector2 PropertyDragPosition { get; private set; }
        public bool PropertyDragHovered { get; private set; }
        public bool PropertyDragActive { get; private set; }
        public Vector2 TypedInputPosition { get; private set; }
        public bool TypedInputActive { get; private set; }
        private string _typedText = "1";
        public bool PropertyValueMouseCaptured => (bool)typeof(Window)
            .GetField("_propertyValueMouseCaptured", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(this)!;
        private static readonly System.Reflection.MethodInfo PropertyDragFloat = typeof(PropertiesPanel)
            .GetMethod("PropertyDragFloat", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

        public void ResetMouseEventCounts()
        {
            MouseMotionEventCount = 0;
            MouseDownEventCount = 0;
            MouseUpEventCount = 0;
        }

        public InputTestWindow() : base(320, 300, "SDL input regression", visible: true, resizable: false)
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
            var io = ImGui.GetIO();
            MouseWheel = io.MouseWheel;
            MouseWheelH = io.MouseWheelH;
            ImGui.SetNextWindowPos(MainViewportPosition + new Vector2(10, 10), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(240, 260), ImGuiCond.Always);
            ImGui.Begin("SDL input test", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove |
                                                ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings);
            if (ImGui.Button("Click target", new Vector2(150, 55))) Activations++;
            ButtonHovered = ImGui.IsItemHovered();
            ButtonActive = ImGui.IsItemActive();
            object?[] dragArgs = ["Property value", PropertyValue, 0.1f, 0f, 100000f, "%.3f", ImGuiSliderFlags.None];
            PropertyDragFloat.Invoke(null, dragArgs);
            PropertyValue = (float)dragArgs[1]!;
            PropertyDragPosition = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * 0.5f;
            PropertyDragHovered = ImGui.IsItemHovered();
            PropertyDragActive = ImGui.IsItemActive();
            ImGui.BeginChild("SDL scroll test", new Vector2(220, 70), ImGuiChildFlags.Borders);
            for (int i = 0; i < 20; i++) ImGui.Text($"Scroll row {i}");
            ScrollPanelHovered = ImGui.IsWindowHovered();
            ScrollPanelPosition = ImGui.GetWindowPos();
            ScrollPanelSize = ImGui.GetWindowSize();
            ScrollPanelMaxY = ImGui.GetScrollMaxY();
            ScrollPanelY = ImGui.GetScrollY();
            ImGui.EndChild();
            ImGui.InputText("Typed value", ref _typedText, 32);
            TypedInputPosition = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * 0.5f;
            TypedInputActive = ImGui.IsItemActive();
            ImGui.End();
        }

        protected override void OnSdlEvent(SDL_Event ev)
        {
            if (ev.type == SDL_EventType.MouseMotion) MouseMotionEventCount++;
            if (ev.type == SDL_EventType.MouseButtonDown) MouseDownEventCount++;
            if (ev.type == SDL_EventType.MouseButtonUp) MouseUpEventCount++;
            if (ev.type == SDL_EventType.MouseWheel)
            {
                MouseWheelEventCount++;
                SDL_MouseWheelEvent wheel = Unsafe.As<SDL_Event, SDL_MouseWheelEvent>(ref ev);
                LastMouseWheelX = wheel.x;
                LastMouseWheelY = wheel.y;
            }
            if (ev.type == SDL_EventType.MouseButtonDown)
            {
                LastMouseDownWindowId = Unsafe.As<SDL_Event, SDL_MouseButtonEvent>(ref ev).windowID;
                LastMouseDownButton = Unsafe.As<SDL_Event, SDL_MouseButtonEvent>(ref ev).button;
            }
        }
    }
}