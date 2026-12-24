using System.Reflection;
using System.Text.Json;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.history;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.material;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static partial class Program
{
    private static void FramesRetiming(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        Services.Initialize();
        try
        {
            var obj = Node("Retimed");
            obj.Keyframes["position.x"] =
            [
                new() { Frame = 10, Value = 1f, InterpolationType = "ease_in" },
                new() { Frame = 20, Value = 2f },
                new() { Frame = 30, Value = 3f },
                new() { Frame = 40, Value = 99f }
            ];
            obj.Keyframes["position.y"] = [new() { Frame = 15, Value = 4f }, new() { Frame = 25, Value = 5f }];
            var timeline = FramesTimeline(obj);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            List<TimelineKeyframe> Track(string path) => (List<TimelineKeyframe>)typeof(Timeline)
                .GetMethod("GetKeyframesForProperty", flags)!.Invoke(timeline, [obj, path])!;
            void Expect(string expected, string message) =>
                Equal(expected, string.Join(",", Track("position.x").Select(k => k.Frame)), message);
            void Preview(double scale) => typeof(Timeline).GetMethod("PreviewKeyframeRetiming", flags)!.Invoke(timeline, [scale]);
            void Finish(bool commit) => typeof(Timeline).GetMethod("FinishKeyframeRetiming", flags)!.Invoke(timeline, [commit]);
            void BeginScale(int pivot)
            {
                timeline.SetCurrentFrame(pivot);
                var mode = Enum.Parse(typeof(Timeline).GetNestedType("KeyframeRetimingMode", BindingFlags.NonPublic)!, "Scale");
                Check((bool)typeof(Timeline).GetMethod("BeginKeyframeRetiming", flags)!
                    .Invoke(timeline, [mode, pivot, 0])!, "Scale gesture starts");
            }
            bool BeginStretch(string path, int frame) => (bool)typeof(Timeline).GetMethod("BeginKeyframeStretch", flags)!
                .Invoke(timeline, [Track(path).Single(k => k.Frame == frame)])!;
            void Select() => SelectFrames(timeline, (obj, "position.x", 10), (obj, "position.x", 20),
                (obj, "position.x", 30), (obj, "position.y", 15), (obj, "position.y", 25));
            Select();
            BeginScale(20);
            Preview(100);
            Expect("0,20,40,40", "Playhead pivot limits scaling at frame zero without destroying preview collisions");
            Equal("10,20,30,40", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)),
                "Preview leaves persisted keys untouched");
            Preview(0.5);
            Expect("15,20,25,40", "Every preview scales from original timing, not the previous preview");
            Preview(-1);
            Expect("20,20,20,40", "Negative scale clamps instead of inverting timing");
            Finish(false);
            Expect("10,20,30,40", "Cancel restores all previewed keys and collisions");
            int previousLength = timeline.MaxFrames;
            BeginScale(0);
            Preview(100);
            Equal(previousLength, timeline.MaxFrames, "Preview does not permanently expand timeline length");
            Finish(false);
            Select();
            Check(!BeginStretch("position.x", 20), "Interior selected key does not start stretching");
            Check(BeginStretch("position.x", 10), "Left selection edge starts stretching");
            Preview(2);
            Expect("0,15,30,40", "Left stretch anchors the opposite edge and clamps at zero");
            Finish(false);
            Check(BeginStretch("position.y", 25), "A row-local right edge starts stretching");
            Preview(2);
            Expect("10,30,40,50", "Row-local handle stretches all selected tracks about the global opposite edge");
            Equal("20,40", string.Join(",", Track("position.y").Select(k => k.Frame)), "Cross-track spacing scales together");
            Finish(false);
            SelectFrames(timeline, (obj, "position.x", 10), (obj, "position.x", 30), (obj, "position.y", 25));
            Check(BeginStretch("position.y", 25), "Single selected key in a row uses nearest selection edge");
            Preview(0.5);
            Expect("10,20,20,40", "Single-key row stretches about the opposite edge");
            Finish(false);

            Select();
            var before = new Dictionary<SceneObject, ProjectSceneObjectEntry>();
            timeline.KeyframesRetiming += owners =>
            {
                foreach (var owner in owners) before.Add(owner, ProjectSceneSerializer.CaptureObjectState(owner));
            };
            BeginScale(0);
            Preview(2);
            Equal(0, before.Count, "Preview does not begin a persistent edit");
            var hierarchy = new SceneHistoryAction.HierarchyState(timeline.Viewport);
            var project = SceneHistoryAction.ProjectState.Capture(ProjectManager.Instance.Manifest);
            Finish(true);
            Equal(1, before.Count, "Commit captures each retimed object once for history");
            Equal("20,40,60", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)),
                "Commit replaces an unselected destination key and saves sorted timing");
            Near(2f, FrameValue(obj, "position.x", 40), "Selected key wins a destination collision");
            Equal("ease_in", obj.Keyframes["position.x"][0].InterpolationType, "Retiming preserves interpolation");
            var action = SceneHistoryAction.Create(before.Select(pair =>
                (pair.Key, pair.Value, ProjectSceneSerializer.CaptureObjectState(pair.Key))), hierarchy, hierarchy, project, project)!;
            Check(action.Apply(timeline.Viewport, null, undo: true), "Retiming undo applies");
            Equal("10,20,30,40", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Undo restores overwritten keys");
            Check(action.Apply(timeline.Viewport, null, undo: false), "Retiming redo applies");
            Equal("20,40,60", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Redo restores retimed keys");

            timeline = FramesTimeline(obj);
            SelectFrames(timeline, (obj, "position.x", 20), (obj, "position.x", 40), (obj, "position.x", 60));
            BeginScale(0);
            Preview(0);
            Finish(true);
            Equal(1, obj.Keyframes["position.x"].Count, "Collapsed selected keys merge only on commit");
            Near(1f, FrameValue(obj, "position.x", 0), "Collision winner is deterministic");
            Equal(1, ((List<TimelineKeyframe>)typeof(Timeline).GetField("_selectedKeyframes", flags)!.GetValue(timeline)!).Count,
                "Merged keys are removed from selection");
            timeline = FramesTimeline(obj);
            SelectFrames(timeline, (obj, "position.y", 30), (obj, "position.y", 50));
            BeginScale(0);
            Preview(10);
            Finish(true);
            Equal(530, timeline.MaxFrames, "Confirmed retiming extends the timeline for later keys");
        }
        finally
        {
            Services.Shutdown();
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void FramesRetimingInput(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        var bindings = Keybinds.Overrides;
        Services.Initialize();
        try
        {
            Keybinds.Reset();
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1800, 900);
            io.DeltaTime = 1f / 60f;
            io.ConfigInputTrickleEventQueue = false;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var obj = Node("Retiming inputs");
            obj.Keyframes["position.x"] =
                [new() { Frame = 10, Value = 1f }, new() { Frame = 20, Value = 2f }, new() { Frame = 30, Value = 3f }];
            var timeline = FramesTimeline(obj);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(Timeline).GetField("_displayRows", flags)!.SetValue(timeline,
                new List<TimelineProperty> { new() { Object = obj, PropertyPath = "position.x", Label = "X" } });
            var selected = (List<TimelineKeyframe>)typeof(Timeline).GetField("_selectedKeyframes", flags)!.GetValue(timeline)!;
            SelectFrames(timeline, (obj, "position.x", 10), (obj, "position.x", 20), (obj, "position.x", 30));
            timeline.SetCurrentFrame(10);
            void Draw(float x = 500, float y = 300, bool textInput = false)
            {
                io.AddMousePosEvent(x, y);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(1500, 0));
                ImGui.SetNextWindowSize(new(300, 900));
                ImGui.Begin("Retiming other panel");
                ImGui.SetWindowFocus();
                ImGui.End();
                io.WantTextInput = textInput;
                ImGui.SetNextWindowPos(new(0, 0));
                ImGui.SetNextWindowSize(new(1400, 700));
                timeline.Render();
                ImGui.Render();
            }
            void ScaleShortcut(bool textInput = false)
            {
                io.AddKeyEvent(ImGuiKey.ModAlt, true);
                io.AddKeyEvent(ImGuiKey.S, true);
                Draw(textInput: textInput);
                io.AddKeyEvent(ImGuiKey.S, false);
                io.AddKeyEvent(ImGuiKey.ModAlt, false);
                Draw();
            }
            void Key(ImGuiKey key, float x = 500, float y = 300)
            {
                io.AddKeyEvent(key, true);
                Draw(x, y);
                io.AddKeyEvent(key, false);
                Draw(x, y);
            }
            Draw();
            Draw();
            ScaleShortcut(textInput: true);
            Check(!timeline.IsRetimingKeyframes, "Text editing blocks scale shortcut");
            ScaleShortcut();
            Check(timeline.IsRetimingKeyframes && !timeline.HasEditFocus, "Alt+S starts scaling on hover without focus");
            Draw(600);
            Equal("10,30,50", string.Join(",", selected.Select(k => k.Frame)), "Mouse motion previews playhead-pivot scaling");
            Key(ImGuiKey.Escape, 600);
            Check(!timeline.IsRetimingKeyframes, "Escape cancels scaling");
            Equal("10,20,30", string.Join(",", selected.Select(k => k.Frame)), "Escape restores original timing");
            ScaleShortcut();
            Draw(600);
            Key(ImGuiKey.Enter, 600);
            Equal("10,30,50", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Enter commits scaling");
            Equal(3, selected.Count, "Confirmation does not also clear the selection");

            ScaleShortcut();
            Draw(550);
            io.AddMouseButtonEvent(1, true);
            Draw(550);
            io.AddMouseButtonEvent(1, false);
            Draw(550);
            Check(!timeline.IsRetimingKeyframes, "Right-click cancels without opening a context menu");
            Equal("10,30,50", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Right-click preserves saved keys");
            ScaleShortcut();
            io.AddMouseButtonEvent(0, true);
            Draw(550);
            io.AddMouseButtonEvent(0, false);
            Draw(550);
            Equal("10,35,60", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Left-click commits scaling once");

            Keybinds.LoadOverrides(new() { ["scaleKeyframes"] = "Ctrl+K", ["stretchKeyframes"] = "Shift" });
            ScaleShortcut();
            Check(!timeline.IsRetimingKeyframes, "Rebinding removes the default scale shortcut");
            io.AddKeyEvent(ImGuiKey.ModCtrl, true);
            Key(ImGuiKey.K);
            io.AddKeyEvent(ImGuiKey.ModCtrl, false);
            Check(timeline.IsRetimingKeyframes, "Custom scale binding starts scaling");
            Key(ImGuiKey.Escape);

            float rulerY = (float)typeof(Timeline).GetField("_timelineAreaTop", flags)!.GetValue(timeline)!;
            float rowY = rulerY + 35f * UiTheme.Scale + ImGui.GetStyle().ItemSpacing.Y;
            float handleX = 8f + 200f * UiTheme.Scale + 60f * 5f;
            Draw(handleX, rowY);
            io.AddKeyEvent(ImGuiKey.ModShift, true);
            io.AddMouseButtonEvent(0, true);
            Draw(handleX, rowY);
            Check(timeline.IsRetimingKeyframes, "Custom stretch modifier plus endpoint drag starts stretching");
            io.AddKeyEvent(ImGuiKey.ModShift, false);
            Draw(handleX + 250, rowY + 80);
            Equal("10,60,110", string.Join(",", selected.Select(k => k.Frame)), "Stretch updates outside the original track row");
            io.AddMouseButtonEvent(0, false);
            Draw(handleX + 250, rowY + 80);
            Draw();
            Check(!timeline.IsRetimingKeyframes, "Releasing outside the original row finishes stretching");
            Equal("10,60,110", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Stretch commits relative spacing");
            Check(!ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel),
                "Retiming confirmation/cancellation does not leak context clicks");

            Keybinds.Reset();
            float leftHandleX = 8f + 200f * UiTheme.Scale + 10f * 5f;
            Draw(leftHandleX, rowY);
            io.AddKeyEvent(ImGuiKey.ModAlt, true);
            io.AddMouseButtonEvent(0, true);
            Draw(leftHandleX, rowY);
            Check(timeline.IsRetimingKeyframes, "Default Alt+drag starts stretching instead of deleting a key");
            Draw(leftHandleX - 25, rowY);
            io.AddMouseButtonEvent(1, true);
            Draw(leftHandleX - 25, rowY);
            io.AddMouseButtonEvent(1, false);
            io.AddMouseButtonEvent(0, false);
            Draw();
            Equal("10,60,110", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Right-click cancels a held stretch");
            Draw(leftHandleX, rowY);
            io.AddMouseButtonEvent(0, true);
            Draw(leftHandleX, rowY);
            Draw(leftHandleX - 50, rowY);
            io.AddMouseButtonEvent(0, false);
            Draw(leftHandleX - 50, rowY);
            io.AddKeyEvent(ImGuiKey.ModAlt, false);
            Draw();
            Equal("0,55,110", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Left-edge stretch commits around the fixed right edge");
            ScaleShortcut();
            Check(timeline.IsRetimingKeyframes, "Scale starts before scene refresh");
            Draw(550);
            timeline.RefreshFromScene();
            Check(!timeline.IsRetimingKeyframes, "Selection/scene refresh cancels active retiming");
            Equal("0,55,110", string.Join(",", obj.Keyframes["position.x"].Select(k => k.Frame)), "Scene refresh preserves original persisted timing");
        }
        finally
        {
            Services.Shutdown();
            Keybinds.LoadOverrides(bindings);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void FramesTimelineShortcuts(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        var bindings = Keybinds.Overrides;
        Services.Initialize();
        try
        {
            Keybinds.Reset();
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1800, 900);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            io.ConfigInputTrickleEventQueue = false;
            var timeline = FramesTimeline();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            float Scale() => (float)typeof(Timeline).GetField("_pixelsPerFrame", flags)!.GetValue(timeline)!;
            float Scroll() => (float)typeof(Timeline).GetField("_hScrollOffset", flags)!.GetValue(timeline)!;
            bool popup = false;
            void Draw(bool hovered = true, bool textInput = false, float? mouseX = null, float? mouseY = null)
            {
                io.AddMousePosEvent(hovered ? mouseX ?? 600 : 1600, mouseY ?? 300);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(1500, 0));
                ImGui.SetNextWindowSize(new(300, 900));
                ImGui.Begin("Other panel");
                ImGui.SetWindowFocus();
                if (popup) ImGui.OpenPopup("Blocking popup");
                if (ImGui.BeginPopup("Blocking popup"))
                {
                    if (!popup) ImGui.CloseCurrentPopup();
                    ImGui.EndPopup();
                }
                ImGui.End();
                io.WantTextInput = textInput;
                ImGui.SetNextWindowPos(new(0, 0));
                ImGui.SetNextWindowSize(new(1400, 700));
                timeline.Render();
                ImGui.Render();
            }
            float RulerPlayheadX()
            {
                var data = ImGui.GetDrawData();
                float rulerTop = (float)typeof(Timeline).GetField("_timelineAreaTop", flags)!.GetValue(timeline)!;
                float minX = float.PositiveInfinity;
                float maxX = float.NegativeInfinity;
                for (int i = 0; i < data.CmdListsCount; i++)
                for (int j = 0; j < data.CmdLists[i].VtxBuffer.Size; j++)
                {
                    var vertex = data.CmdLists[i].VtxBuffer[j];
                    if (vertex.Col != 0xFF3377FF || vertex.Pos.Y < rulerTop ||
                        vertex.Pos.Y > rulerTop + 24f * UiTheme.Scale) continue;
                    minX = Math.Min(minX, vertex.Pos.X);
                    maxX = Math.Max(maxX, vertex.Pos.X);
                }
                Check(float.IsFinite(minX), "Ruler playhead is drawn");
                return (minX + maxX) * 0.5f;
            }
            void Press(ImGuiKey key, bool hovered = true, bool textInput = false)
            {
                io.AddKeyEvent(key, true);
                Draw(hovered, textInput);
                io.AddKeyEvent(key, false);
                Draw(hovered);
            }
            Draw();
            Draw();
            Check(timeline.IsWindowHovered && !timeline.HasEditFocus, "Timeline hovered without keyboard focus");
            Press(ImGuiKey.RightArrow);
            Equal(1, timeline.CurrentFrame, "Hover right arrow advances exactly one frame");
            Press(ImGuiKey.LeftArrow);
            Press(ImGuiKey.LeftArrow);
            Equal(0, timeline.CurrentFrame, "Hover left arrow clamps at frame zero");
            timeline.SetCurrentFrame(timeline.MaxFrames);
            Press(ImGuiKey.RightArrow);
            Equal(timeline.MaxFrames, timeline.CurrentFrame, "Hover right arrow clamps at timeline end");
            Press(ImGuiKey.Home);
            Equal(0, timeline.CurrentFrame, "Hover Home jumps to the start");
            Press(ImGuiKey.RightArrow, hovered: false);
            Equal(0, timeline.CurrentFrame, "Unfocused, unhovered timeline ignores navigation");
            Press(ImGuiKey.RightArrow, textInput: true);
            Equal(0, timeline.CurrentFrame, "Text editing blocks hover navigation");
            popup = true;
            Draw();
            Press(ImGuiKey.RightArrow);
            Equal(0, timeline.CurrentFrame, "Open popup blocks navigation");
            popup = false;
            Draw();
            Draw();
            Keybinds.LoadOverrides(new() { ["stepForward"] = "K" });
            Press(ImGuiKey.RightArrow);
            Equal(0, timeline.CurrentFrame, "Hover navigation respects rebound keys");
            Press(ImGuiKey.K);
            Equal(1, timeline.CurrentFrame, "Rebound navigation works on hover");

            Draw();
            float before = Scale();
            float anchor = (Scroll() + 400f) / before;
            io.AddKeyEvent(ImGuiKey.ModCtrl, true);
            io.AddMouseWheelEvent(0, 1);
            Draw();
            Draw();
            Near(before * 1.25f, Scale(), "Ctrl wheel zooms in");
            Near(anchor, (Scroll() + 400f) / Scale(), "Zoom preserves frame under mouse");
            io.AddMouseWheelEvent(0, -1);
            Draw();
            Draw();
            Near(before, Scale(), "Ctrl wheel zooms out");
            io.AddKeyEvent(ImGuiKey.ModCtrl, false);
            float scrollBeforeShiftWheel = Scroll();
            io.AddKeyEvent(ImGuiKey.ModShift, true);
            io.AddMouseWheelEvent(0, -1);
            Draw();
            Draw();
            Near(before, Scale(), "Shift wheel does not zoom");
            Check(Scroll() > scrollBeforeShiftWheel, "Shift wheel pans the timeline horizontally");
            io.AddKeyEvent(ImGuiKey.ModShift, false);
            io.AddMouseWheelEvent(0, -1);
            Draw();
            Draw();
            Near(before, Scale(), "Plain wheel does not zoom");
            io.AddKeyEvent(ImGuiKey.ModShift, true);
            io.AddMouseWheelEvent(0, 1);
            Draw(hovered: false);
            Near(before, Scale(), "Wheel outside timeline does not zoom");
            Draw();
            Draw();
            io.AddKeyEvent(ImGuiKey.ModShift, false);
            io.AddMouseWheelEvent(0, 100);
            io.AddKeyEvent(ImGuiKey.ModCtrl, true);
            Draw();
            Draw();
            Near(40f, Scale(), "Ctrl wheel clamps to maximum zoom");
            float scrollAtLimit = Scroll();
            io.AddMouseWheelEvent(0, 1);
            Draw();
            Draw();
            Near(scrollAtLimit, Scroll(), "Ctrl wheel at maximum zoom does not pan");
            io.AddMouseWheelEvent(0, -100);
            Draw();
            Draw();
            Near(1f, Scale(), "Ctrl wheel clamps to minimum zoom");
            scrollAtLimit = Scroll();
            io.AddMouseWheelEvent(0, -1);
            Draw();
            Draw();
            Near(scrollAtLimit, Scroll(), "Ctrl wheel at minimum zoom does not pan");
            io.AddKeyEvent(ImGuiKey.ModCtrl, false);
            io.AddKeyEvent(ImGuiKey.ModShift, false);

            timeline.SetCurrentFrame(120);
            typeof(Timeline).GetField("_pixelsPerFrame", flags)!.SetValue(timeline, 5f);
            Draw();
            float playheadAtStart = RulerPlayheadX();
            typeof(Timeline).GetField("_pendingHScrollOffset", flags)!.SetValue(timeline, 400f);
            Draw();
            Draw();
            Draw();
            Near(400f, Scroll(), "Timeline horizontal scroll is applied to the track area");
            Near(playheadAtStart - 400f, RulerPlayheadX(), "Ruler playhead follows horizontal track scrolling");

            float leftColumnWidth = (float)typeof(Timeline).GetProperty("LeftColumnWidth",
                BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            float rulerY = (float)typeof(Timeline).GetField("_timelineAreaTop", flags)!.GetValue(timeline)!;
            float rulerClickX = timeline.WindowPos.X + ImGui.GetStyle().WindowPadding.X + leftColumnWidth +
                100 * Scale() - Scroll();
            io.AddMouseButtonEvent((int)ImGuiMouseButton.Left, true);
            Draw(mouseX: rulerClickX, mouseY: rulerY + 5f);
            io.AddMouseButtonEvent((int)ImGuiMouseButton.Left, false);
            Draw(mouseX: rulerClickX, mouseY: rulerY + 5f);
            Equal(100, timeline.CurrentFrame, "Ruler click seeks to the scrolled frame");

            timeline.SetCurrentFrame(900);
            typeof(Timeline).GetField("_pixelsPerFrame", flags)!.SetValue(timeline, 1f);
            typeof(Timeline).GetField("_pendingHScrollOffset", flags)!.SetValue(timeline, 800f);
            Draw();
            Draw();
            Draw();
            Near(800f, Scroll(), "Zoomed-out timeline can scroll to a playhead beyond the project length");
            Near(rulerClickX, RulerPlayheadX(), "Late playhead aligns with its frame after scrolling");
        }
        finally
        {
            Services.Shutdown();
            Keybinds.LoadOverrides(bindings);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void FramesPlaybackRegionResize(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        var bindings = Keybinds.Overrides;
        Services.Initialize();
        try
        {
            Keybinds.Reset();
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1800, 900);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            io.ConfigInputTrickleEventQueue = false;
            var timeline = FramesTimeline();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var regionStart = typeof(Timeline).GetField("_playbackRegionStart", flags)!;
            var regionEnd = typeof(Timeline).GetField("_playbackRegionEnd", flags)!;
            var pixelsPerFrame = typeof(Timeline).GetField("_pixelsPerFrame", flags)!;
            var scrollOffset = typeof(Timeline).GetField("_hScrollOffset", flags)!;
            var pendingScroll = typeof(Timeline).GetField("_pendingHScrollOffset", flags)!;
            var maxFrames = typeof(Timeline).GetField("_maxFrames", flags)!;
            var trackViewportWidth = typeof(Timeline).GetField("_trackViewportWidth", flags)!;
            var rulerTop = typeof(Timeline).GetField("_timelineAreaTop", flags)!;
            float leftColumnWidth = 0f;
            void SetRegion(int? start, int? end)
            {
                regionStart.SetValue(timeline, start);
                regionEnd.SetValue(timeline, end);
            }
            (int Start, int End) Region() => ((int?)regionStart.GetValue(timeline) ?? -1, (int?)regionEnd.GetValue(timeline) ?? -1);
            float RulerX(int frame) => timeline.WindowPos.X + ImGui.GetStyle().WindowPadding.X + leftColumnWidth +
                                       frame * (float)pixelsPerFrame.GetValue(timeline)! - (float)scrollOffset.GetValue(timeline)!;
            float RulerLeft() => timeline.WindowPos.X + ImGui.GetStyle().WindowPadding.X + leftColumnWidth;
            float RulerY() => (float)rulerTop.GetValue(timeline)! + 10f * UiTheme.Scale;
            void Draw(float x = -100, float y = -100, bool left = false, bool right = false)
            {
                io.AddMousePosEvent(x, y);
                io.AddMouseButtonEvent((int)ImGuiMouseButton.Left, left);
                io.AddMouseButtonEvent((int)ImGuiMouseButton.Right, right);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(0, 0));
                ImGui.SetNextWindowSize(new(1400, 700));
                timeline.Render();
                ImGui.Render();
            }

            SetRegion(10, 20);
            timeline.SetCurrentFrame(73);
            pixelsPerFrame.SetValue(timeline, 10f);
            pendingScroll.SetValue(timeline, 80f);
            Draw();
            Draw();
            Draw();
            Near(80f, (float)scrollOffset.GetValue(timeline)!, "Ruler scroll is applied before endpoint dragging");
            leftColumnWidth = (float)typeof(Timeline).GetProperty("LeftColumnWidth",
                BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            float y = RulerY();
            float startX = RulerX(10);
            Draw(startX, y, left: true);
            Equal(0, (int)typeof(Timeline).GetField("_draggedPlaybackRegionHandle", flags)!.GetValue(timeline)!,
                "Left endpoint captures the drag");
            io.AddKeyEvent(ImGuiKey.ModAlt, true);
            io.AddKeyEvent(ImGuiKey.S, true);
            Draw(startX + 50f, y, left: true);
            Check(!timeline.IsRetimingKeyframes, "Scale shortcut is blocked while dragging a region handle");
            io.AddKeyEvent(ImGuiKey.S, false);
            io.AddKeyEvent(ImGuiKey.ModAlt, false);
            Draw(startX + 50f, y + 100f, left: true);
            Draw(startX + 50f, y + 100f);
            Equal((15, 20), Region(), "Left handle resizes with the current zoom and scroll after leaving the ruler");
            Equal(73, timeline.CurrentFrame, "Resizing the left handle preserves the playhead");

            float endX = RulerX(20);
            Draw(endX, y, left: true);
            Draw(endX + 40f, y, left: true);
            Draw(endX + 40f, y + 100f, left: true);
            Draw(endX + 40f, y + 100f);
            Equal((15, 24), Region(), "Right handle resizes independently");
            Equal(73, timeline.CurrentFrame, "Resizing the right handle preserves the playhead");

            pendingScroll.SetValue(timeline, 0f);
            Draw();
            Draw();
            Draw();
            float rulerLeft = timeline.WindowPos.X + ImGui.GetStyle().WindowPadding.X + leftColumnWidth;
            float leftHandleX = RulerX(15);
            Draw(leftHandleX, y, left: true);
            Draw(rulerLeft - 100f, y, left: true);
            Draw(rulerLeft - 100f, y + 100f, left: true);
            Draw(rulerLeft - 100f, y + 100f);
            Equal((0, 24), Region(), "Left endpoint clamps at frame zero");

            endX = RulerX(24);
            Draw(endX, y, left: true);
            Draw(rulerLeft - 100f, y, left: true);
            Draw(rulerLeft - 100f, y + 100f, left: true);
            Draw(rulerLeft - 100f, y + 100f);
            Equal((0, 1), Region(), "Right endpoint stays at least one frame after the start");

            SetRegion(10, 11);
            pixelsPerFrame.SetValue(timeline, 2f);
            pendingScroll.SetValue(timeline, 0f);
            Draw();
            Draw();
            Draw();
            y = RulerY();
            startX = RulerX(10);
            Draw(startX + 0.25f, y, left: true);
            Draw(startX - 20f, y, left: true);
            Draw(startX - 20f, y + 100f, left: true);
            Draw(startX - 20f, y + 100f);
            Equal((0, 11), Region(), "Nearest endpoint wins when handle hit areas overlap");
            Equal(73, timeline.CurrentFrame, "Overlapping handle drag still preserves the playhead");

            float seekX = RulerX(40);
            Draw(seekX, y, left: true);
            Draw(seekX, y);
            Equal(40, timeline.CurrentFrame, "Left click away from handles still seeks");

            SetRegion(null, null);
            timeline.SetCurrentFrame(73);
            float regionAnchorX = RulerX(50);
            Draw(regionAnchorX, y, right: true);
            Draw(RulerX(55), y, right: true);
            Draw(RulerX(55), y);
            Equal((50, 55), Region(), "Right drag still creates a playback region");
            Equal(73, timeline.CurrentFrame, "Right-drag region creation preserves the playhead");

            maxFrames.SetValue(timeline, 10000);
            pixelsPerFrame.SetValue(timeline, 2f);
            pendingScroll.SetValue(timeline, 5000f);
            Draw();
            Draw();
            Draw();
            y = RulerY();
            float rulerRight = RulerLeft() + (float)trackViewportWidth.GetValue(timeline)!;
            float creationAnchorX = RulerX(2520);
            Draw(creationAnchorX, y, right: true);
            Draw(rulerRight + 80f, y, right: true);
            float creationScroll = (float)scrollOffset.GetValue(timeline)!;
            int creationEnd = Region().End;
            Draw(rulerRight + 80f, y, right: true);
            Draw(rulerRight + 80f, y, right: true);
            Check((float)scrollOffset.GetValue(timeline)! > creationScroll,
                "Creating a region scrolls right while held beyond the ruler edge");
            Check(Region().End > creationEnd, "A stationary right-edge drag continues moving the new endpoint");
            Equal(73, timeline.CurrentFrame, "Edge scrolling during region creation preserves the playhead");
            Draw(rulerRight + 80f, y);
            float releasedCreationScroll = (float)scrollOffset.GetValue(timeline)!;
            Draw(rulerRight + 80f, y);
            Near(releasedCreationScroll, (float)scrollOffset.GetValue(timeline)!,
                "Creation edge scrolling stops after releasing the drag");

            SetRegion(2520, 2530);
            pendingScroll.SetValue(timeline, 5000f);
            Draw();
            Draw();
            Draw();
            y = RulerY();
            float edgeScrollHandleX = RulerX(2520);
            Draw(edgeScrollHandleX, y, left: true);
            Draw(RulerLeft() - 80f, y, left: true);
            float resizeScroll = (float)scrollOffset.GetValue(timeline)!;
            int resizedStart = Region().Start;
            Draw(RulerLeft() - 80f, y, left: true);
            Draw(RulerLeft() - 80f, y, left: true);
            Check((float)scrollOffset.GetValue(timeline)! < resizeScroll,
                "Resizing a region scrolls left while held beyond the ruler edge");
            Check(Region().Start < resizedStart, "A stationary left-edge drag continues moving the existing endpoint");
            Equal(73, timeline.CurrentFrame, "Edge scrolling during region resizing preserves the playhead");
            Draw(RulerLeft() - 80f, y);
            float releasedResizeScroll = (float)scrollOffset.GetValue(timeline)!;
            Draw(RulerLeft() - 80f, y);
            Near(releasedResizeScroll, (float)scrollOffset.GetValue(timeline)!,
                "Resize edge scrolling stops after releasing the drag");

            pendingScroll.SetValue(timeline, 0f);
            Draw();
            Draw();
            Draw();
            float contextX = RulerX(40);
            Draw(contextX, y, right: true);
            Draw(contextX, y);
            Check(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel),
                "Right-click without dragging still opens the ruler context menu");
        }
        finally
        {
            Services.Shutdown();
            Keybinds.LoadOverrides(bindings);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static void FramesBackwardSeekBeforeFirstKey(Fixture f)
    {
        var obj = Node("Animated object");
        obj.SetLocalPosition(new vec3(0, 7, 0));
        obj.Modifiers = [new() { Type = SceneModifierType.Array }];
        string modifier = $"modifier.{obj.Modifiers[0].Id}";
        obj.Keyframes["position.x"] =
        [
            new() { Frame = 30, Value = 12f },
            new() { Frame = 10, Value = 4f }
        ];
        obj.Keyframes["visible"] = [new() { Frame = 10, Value = true }, new() { Frame = 30, Value = false }];
        obj.Keyframes[$"{modifier}.distance"] = [new() { Frame = 10, Value = 2f }, new() { Frame = 30, Value = 6f }];
        obj.Keyframes[$"{modifier}.target"] =
            [new() { Frame = 10, Value = "first-path" }, new() { Frame = 30, Value = "last-path" }];
        var child = Node("Imported rotation");
        child.Keyframes["mirotation.z"] = [new() { Frame = 10, Value = 15f }, new() { Frame = 30, Value = 60f }];
        obj.AddChild(child);
        var light = new LightSceneObject();
        light.AssignObjectId();
        light.Keyframes["light.energy"] = [new() { Frame = 20, Value = 3f }];
        var timeline = FramesTimeline(obj, light);
        timeline.LoadKeyframesForAllObjects([child]);
        void CheckFirstPose()
        {
            Near(4, obj.LocalPosition.x, "Backward seek holds earliest transform key");
            Near(7, obj.LocalPosition.y, "Unkeyed transform component is preserved");
            Check(obj.ObjectVisible, "Backward seek restores first discrete key");
            Near(2, obj.Modifiers[0].Distance, "Backward seek restores first modifier key");
            Equal("first-path", obj.Modifiers[0].PathObjectId, "Backward seek restores first reference key");
            var rotation = MineImatorLoader.ConvertMiRotationMatrix([0f, 0f, 15f]);
            Near(MineImatorLoader.MatrixToEulerRzRyRx(rotation), child.LocalRotation,
                "Backward seek restores first imported rotation key");
            Near(3, light.LightEnergy, "Single-key track holds its value before the key");
        }
        Services.Initialize();
        try
        {
            foreach (int earlier in new[] { 0, 9, 10 })
            {
                timeline.SetCurrentFrame(30);
                Near(12, obj.LocalPosition.x, "Later transform key is applied");
                Check(!obj.ObjectVisible, "Later discrete key is applied");
                timeline.SetCurrentFrame(earlier);
                CheckFirstPose();
                timeline.SetCurrentFrame(30);
                timeline.SetCurrentFrameForRender(earlier);
                CheckFirstPose();
            }
            timeline.SetCurrentFrame(20);
            Near(8, obj.LocalPosition.x, "Interpolation between keys is preserved");
            Near(4, obj.Modifiers[0].Distance, "Modifier interpolation is preserved");
            timeline.SetCurrentFrame(30);
            typeof(Timeline).GetMethod("JumpToStart", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(timeline, null);
            CheckFirstPose();
            timeline.SetCurrentFrame(10);
            typeof(Timeline).GetMethod("StepBackward", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(timeline, null);
            CheckFirstPose();
        }
        finally
        {
            Services.Shutdown();
        }
    }

    private static void FramesTimelineLength(Fixture f)
    {
        var obj = Node("Short animation");
        var timeline = FramesTimeline(obj);
        foreach (int end in new[] { 10, 120, 300, 600 })
        {
            obj.Keyframes.Clear();
            timeline.ImportProjectState(new() { MaxFrames = end });
            timeline.RefreshFromScene();
            Equal(end, timeline.MaxFrames, "Empty scene refresh changed timeline end");
            obj.Keyframes["position.x"] = [new() { Frame = end, Value = 1f }];
            timeline.RefreshFromScene();
            Equal(end, timeline.MaxFrames, "Key at timeline end changed timeline length");
            var saved = timeline.ExportProjectState();
            var restored = FramesTimeline(obj);
            restored.ImportProjectState(saved);
            restored.RefreshFromScene();
            Equal(end, restored.MaxFrames, "Saved timeline end did not survive reload and refresh");
            obj.Keyframes["position.x"].Add(new() { Frame = end + 1, Value = 2f });
            timeline.RefreshFromScene();
            Equal(end + 31, timeline.MaxFrames, "Key past timeline end did not add 30 frames of padding");
        }
    }

    private static void FramesTimelineSectionVisibility(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        Services.Initialize();
        try
        {
            Localization.SetLanguage("en_us");

            var obj = Node("Rose");
            obj.Keyframes["position.x"] = [new() { Frame = 0, Value = 0f }];
            var timeline = FramesTimeline(obj);
            SelectionManager.Instance.ClearSelection();
            SelectionManager.Instance.SelectObject(obj);
            timeline.RefreshFromScene();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var rows = (List<TimelineProperty>)typeof(Timeline).GetField("_displayRows", flags)!.GetValue(timeline)!;
            Equal("Rose", rows.Single(row => row.PropertyPath == "__header__").Label,
                "Timeline object header contains only the object name");

            var markers = (List<TimelineMarker>)typeof(Timeline).GetField("_markers", flags)!.GetValue(timeline)!;
            markers.Add(new TimelineMarker { Frame = 42, Label = "Shot" });
            var audioTracks = (List<TimelineAudioTrack>)typeof(Timeline).GetField("_audioTracks", flags)!.GetValue(timeline)!;
            audioTracks.Add(new TimelineAudioTrack());

            var showMarkers = typeof(Timeline).GetField("_showMarkers", flags)!;
            var showAudioTracks = typeof(Timeline).GetField("_showAudioTracks", flags)!;
            var calculateTrackAreaHeight = typeof(Timeline).GetMethod("CalculateTrackAreaHeight", flags)!;
            var audioHeight = (float)typeof(Timeline).GetMethod("RenderAudioTracksHeight", flags)!.Invoke(timeline, null)!;
            float TrackAreaHeight(float visibleAudioHeight) => (float)calculateTrackAreaHeight.Invoke(timeline,
                [1200f, 30f, visibleAudioHeight])!;

            float allSectionsHeight = TrackAreaHeight(audioHeight);
            Check((bool)showMarkers.GetValue(timeline)!, "Markers are visible by default");
            Check((bool)showAudioTracks.GetValue(timeline)!, "Audio tracks are visible by default");
            showMarkers.SetValue(timeline, false);
            Check(!(bool)showMarkers.GetValue(timeline)!, "Markers visibility can be disabled");
            float noMarkersHeight = TrackAreaHeight(audioHeight);
            float markerHeight = Convert.ToSingle(typeof(Timeline).GetProperty("MarkerRowHeight",
                BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null));
            Near(markerHeight, allSectionsHeight - noMarkersHeight,
                "Hidden markers return their space to keyframe tracks");

            showAudioTracks.SetValue(timeline, false);
            Check(!(bool)showAudioTracks.GetValue(timeline)!, "Audio tracks visibility can be disabled");
            float noSectionsHeight = TrackAreaHeight(0f);
            Near(audioHeight, noMarkersHeight - noSectionsHeight,
                "Hidden audio tracks return their space to keyframe tracks");
            Equal(1, markers.Count, "Hiding sections preserves marker data");
            Equal(1, audioTracks.Count, "Hiding sections preserves audio track data");

            showAudioTracks.SetValue(timeline, true);
            showMarkers.SetValue(timeline, true);
            Check((bool)showMarkers.GetValue(timeline)!, "Markers visibility can be restored");
            Check((bool)showAudioTracks.GetValue(timeline)!, "Audio tracks visibility can be restored");
            Near(allSectionsHeight, TrackAreaHeight(audioHeight),
                "Restoring sections returns track height to its original size");
            Equal("Audio Tracks", Localization.T("text.panel.timeline.audio_tracks"),
                "Audio Tracks visibility label is localized");
            Equal(1, markers.Count, "Restoring sections preserves marker data");
            Equal(1, audioTracks.Count, "Restoring sections preserves audio track data");
        }
        finally
        {
            SelectionManager.Instance.ClearSelection();
            Services.Shutdown();
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void FramesTimelineMaxInput(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1800, 900);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var timeline = FramesTimeline();
            var drawControls = typeof(Timeline).GetMethod("RenderTransportControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
            uint maxId = 0;
            void Draw(float x = -100, float y = -100, bool click = false)
            {
                io.AddMousePosEvent(x, y);
                io.AddMouseButtonEvent(0, click);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(0, 0));
                ImGui.SetNextWindowSize(io.DisplaySize);
                ImGui.Begin("Timeline inputs");
                maxId = ImGui.GetID("##maxf");
                drawControls.Invoke(timeline, null);
                ImGui.End();
                ImGui.Render();
            }
            Draw();
            Draw();
            System.Numerics.Vector2 input = default;
            for (int y = 25; y < 150 && input == default; y += 5)
                for (int x = 10; x < 1750; x += 5)
                {
                    Draw(x, y);
                    if (context.HoveredId != maxId) continue;
                    input = new(x, y);
                    break;
                }
            Check(input != default, "Maximum frames control not reachable");
            io.AddKeyEvent(ImGuiKey.ModCtrl, true);
            Draw(input.X, input.Y, click: true);
            Draw(input.X, input.Y);
            io.AddKeyEvent(ImGuiKey.ModCtrl, false);
            Draw(input.X, input.Y);
            Check(io.WantTextInput, "Maximum frames control did not enter text editing");
            io.AddInputCharactersUTF8("600");
            Draw(input.X, input.Y);
            io.AddKeyEvent(ImGuiKey.Enter, true);
            Draw(input.X, input.Y);
            io.AddKeyEvent(ImGuiKey.Enter, false);
            Draw();
            Equal(600, timeline.MaxFrames, "Typed maximum frames was lost");
            Equal(30f, timeline.ExportProjectState().FrameRate, "Editing maximum frames changed FPS");
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static Timeline FramesTimeline(params SceneObject[] objects)
    {
        var viewport = new Viewport();
        viewport.SceneObjects.AddRange(objects);
        var timeline = new Timeline { Viewport = viewport };
        timeline.LoadKeyframesForAllObjects(objects);
        return timeline;
    }

    private static void SelectFrames(Timeline timeline, params (SceneObject Object, string Path, int Frame)[] addresses)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var selected = (List<TimelineKeyframe>)typeof(Timeline).GetField("_selectedKeyframes", flags)!.GetValue(timeline)!;
        var owners = (Dictionary<TimelineKeyframe, (SceneObject obj, string path)>)typeof(Timeline).GetField("_keyframeOwners", flags)!.GetValue(timeline)!;
        selected.Clear();
        owners.Clear();
        foreach (var address in addresses)
        {
            var keys = (List<TimelineKeyframe>)typeof(Timeline).GetMethod("GetKeyframesForProperty", flags)!
                .Invoke(timeline, [address.Object, address.Path])!;
            var key = keys.Single(key => key.Frame == address.Frame);
            selected.Add(key);
            owners.Add(key, (address.Object, address.Path));
        }
    }

    private static unsafe void FramesTextMeshKeyframes(Fixture fixture)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        SelectionManager.Instance.ClearSelection();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1000, 1800);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var obj = Node("Text mesh");
            obj.ObjectType = "Text Mesh";
            obj.SpawnCategory = "Primitives";
            obj.TextMeshBaseString = "Base text";
            obj.TextMeshStringOverride = "";
            var timeline = FramesTimeline(obj);
            timeline.SetCurrentFrame(7);
            var panel = new PropertiesPanel { Viewport = timeline.Viewport, Timeline = timeline };
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(PropertiesPanel).GetField("_currentObject", flags)!.SetValue(panel, obj);
            var contextPath = typeof(PropertiesPanel).GetField("_ctxPropertyPath", flags)!;
            var openContext = typeof(PropertiesPanel).GetField("_openPropContextMenu", flags)!;
            var drawProperties = typeof(PropertiesPanel).GetMethod("RenderObjectProperties", flags)!;
            var drawContext = typeof(PropertiesPanel).GetMethod("RenderPropertyContextMenu", flags)!;
            string addKeyLabel = Localization.Label("text.panel.properties.add_keyframe_at_current_frame",
                "Add Keyframe at Current Frame");
            bool showContext = false;
            uint hovered = 0, addKeyId = 0;
            System.Numerics.Vector2 popupPosition = default, popupSize = default;
            void Draw(float x = -100, float y = -100, bool left = false, bool right = false)
            {
                io.AddMousePosEvent(x, y);
                io.AddMouseButtonEvent(0, left);
                io.AddMouseButtonEvent(1, right);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new System.Numerics.Vector2(700, 1700), ImGuiCond.Always);
                ImGui.Begin("Text mesh properties");
                if (ImGui.BeginTabBar("Text mesh properties tabs") &&
                    ImGui.BeginTabItem(Localization.Label("text.common.object", "Object")))
                {
                    ImGui.BeginChild("##ObjectProperties", System.Numerics.Vector2.Zero, ImGuiChildFlags.AlwaysUseWindowPadding);
                    ImGui.GetStateStorage().SetInt(ImGui.GetID(Localization.Label("text.common.text_mesh", "Text Mesh")), 1);
                    drawProperties.Invoke(panel, null);
                    ImGui.EndChild();
                    ImGui.EndTabItem();
                    ImGui.EndTabBar();
                }
                if ((bool)openContext.GetValue(panel)!)
                {
                    openContext.SetValue(panel, false);
                    if (showContext)
                    {
                        typeof(PropertiesPanel).GetField("_propertyContextObject", flags)!.SetValue(panel, obj);
                        ImGui.OpenPopup("##prop_keyframe_ctx");
                    }
                }
                if (showContext)
                {
                    drawContext.Invoke(panel, null);
                    if (ImGui.BeginPopup("##prop_keyframe_ctx"))
                    {
                        popupPosition = ImGui.GetWindowPos();
                        popupSize = ImGui.GetWindowSize();
                        addKeyId = ImGui.GetID(addKeyLabel);
                        ImGui.EndPopup();
                    }
                }
                hovered = context.HoveredId;
                ImGui.End();
                ImGui.Render();
            }

            Draw();
            Draw();
            float overrideY = -1;
            for (int y = 50; y < 1650; y += 3)
            {
                contextPath.SetValue(panel, null);
                Draw(45, y, right: true);
                bool found = (string?)contextPath.GetValue(panel) == "text.string";
                Draw();
                if (found) { overrideY = y; break; }
            }
            Check(overrideY >= 0, "String Override exposes a property context menu");
            showContext = true;
            Draw(45, overrideY, right: true);
            Draw(45, overrideY);
            Draw();
            float addKeyY = -1;
            for (int y = (int)popupPosition.Y + 4; y < popupPosition.Y + popupSize.Y - 4; y++)
            {
                Draw(popupPosition.X + 20, y);
                if (hovered == addKeyId) { addKeyY = y; break; }
            }
            Check(addKeyY >= 0, "String Override menu offers manual keying");
            Draw(popupPosition.X + 20, addKeyY, left: true);
            Draw(popupPosition.X + 20, addKeyY);
            Draw();
            Equal("", obj.Keyframes["text.string"].Single(key => key.Frame == 7).Value,
                "Manual key preserves an empty String Override instead of capturing Base String");

            var propertyPaths = (IEnumerable<string>)typeof(Timeline).GetMethod("GetKeyframePropertyPaths",
                BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [obj])!;
            foreach (string path in new[] { "text.string", "text.font", "text.extruded", "text.extrusion_depth",
                         "text.face_camera", "text.horizontal_alignment", "text.vertical_alignment", "text.antialiasing",
                         "text.font_size", "text.outline_enabled", "text.outline_thickness", "text.outline.r",
                         "text.outline.g", "text.outline.b", "text.outline.a" })
                Check(propertyPaths.Contains(path), $"Text Mesh whole-object keying includes {path}");
            Check(!propertyPaths.Contains("text.base_string"), "Base String is not a keyframe channel");

            typeof(Timeline).GetField("_autoKeyframe", flags)!.SetValue(timeline, true);
            timeline.SetCurrentFrame(10);
            obj.TextMeshStringOverride = "Animated text";
            timeline.RecordAutoKeyframe(obj, "text.string");
            Equal("Animated text", obj.Keyframes["text.string"].Single(key => key.Frame == 10).Value,
                "Auto-key records the String Override channel");

            obj.TextMeshFontSize = 20f;
            timeline.AddKeyframeForProperty(obj, "text.font_size", 0);
            obj.TextMeshFontSize = 40f;
            timeline.AddKeyframeForProperty(obj, "text.font_size", 10);
            obj.TextMeshExtrusionDepth = 0.1f;
            timeline.AddKeyframeForProperty(obj, "text.extrusion_depth", 0);
            obj.TextMeshExtrusionDepth = 0.5f;
            timeline.AddKeyframeForProperty(obj, "text.extrusion_depth", 10);
            obj.TextMeshOutlineColor = vec4.Zero;
            foreach (string component in new[] { "r", "g", "b", "a" })
                timeline.AddKeyframeForProperty(obj, $"text.outline.{component}", 0);
            obj.TextMeshOutlineColor = new vec4(0.2f, 0.4f, 0.6f, 0.8f);
            foreach (string component in new[] { "r", "g", "b", "a" })
                timeline.AddKeyframeForProperty(obj, $"text.outline.{component}", 10);
            obj.TextMeshExtruded = false;
            obj.TextMeshFaceCamera = false;
            timeline.AddKeyframeForProperty(obj, "text.extruded", 0);
            timeline.AddKeyframeForProperty(obj, "text.face_camera", 0);
            obj.TextMeshExtruded = true;
            obj.TextMeshFaceCamera = true;
            timeline.AddKeyframeForProperty(obj, "text.extruded", 10);
            timeline.AddKeyframeForProperty(obj, "text.face_camera", 10);

            SelectionManager.Instance.SelectObject(obj);
            typeof(Timeline).GetMethod("RebuildDisplayRows", flags)!.Invoke(timeline, null);
            var rows = (List<TimelineProperty>)typeof(Timeline).GetField("_displayRows", flags)!.GetValue(timeline)!;
            foreach (string path in new[] { "text.string", "text.extruded", "text.extrusion_depth", "text.face_camera" })
                Check(rows.Any(row => row.Object == obj && row.PropertyPath == path), $"Timeline displays {path}");
            Check(!rows.Any(row => row.PropertyPath == "text.base_string"), "Timeline has no Base String row");

            timeline.SetCurrentFrame(5);
            Equal("", timeline.GetPropertyValue(obj, "text.string"), "String Override holds the previous discrete value");
            Equal("Base text", obj.GetEffectiveTextMeshString(), "Empty override falls back to Base String");
            Near(30f, obj.TextMeshFontSize, "Font Size interpolates during playback");
            Near(0.3f, obj.TextMeshExtrusionDepth, "Extrusion Depth interpolates during playback");
            Near(0.1f, obj.TextMeshOutlineColor.x, "Outline Color interpolates during playback");
            Check(!obj.TextMeshExtruded && !obj.TextMeshFaceCamera, "Text toggles hold their earlier values between keys");
            timeline.SetCurrentFrame(10);
            Equal("Animated text", timeline.GetPropertyValue(obj, "text.string"), "String Override applies at its key");
            Check(obj.TextMeshExtruded && obj.TextMeshFaceCamera, "Extrusion and Face Camera apply at their keys");
            timeline.SetCurrentFrame(0);
            Equal("", timeline.GetPropertyValue(obj, "text.string"), "Backward seeking restores the empty override");
            Equal("Base text", obj.TextMeshBaseString, "Timeline playback never animates Base String");
        }
        finally
        {
            SelectionManager.Instance.ClearSelection();
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static float FrameValue(SceneObject obj, string path, int frame) =>
        Convert.ToSingle(obj.Keyframes[path].Single(key => key.Frame == frame).Value is JsonElement json
            ? json.GetSingle() : obj.Keyframes[path].Single(key => key.Frame == frame).Value);

    private static void FramesRoundtrip(Fixture f)
    {
        var source = Node("Source");
        source.Keyframes["position.x"] =
        [
            new() { Frame = 5, Value = -4f },
            new() { Frame = 20, Value = 2f, InterpolationType = "ease-in-quadratic" },
            new() { Frame = 30, Value = 12f, InterpolationType = "instant" }
        ];
        source.Keyframes["visible"] = [new() { Frame = 25, Value = false }];
        var timeline = FramesTimeline(source);
        SelectFrames(timeline, (source, "position.x", 20), (source, "position.x", 30), (source, "visible", 25));
        string path = f.NewPath(".nxFrames");
        timeline.CopySelectedKeyframes();
        timeline.ExportSelectedKeyframes(path);
        Check(timeline.HasClipboardKeyframes, "Export destroyed clipboard");
        var manifest = NxFramesFile.Read(path);
        Equal(1, manifest.Objects.Count, "Source count");
        Equal(2, manifest.Objects[0].Tracks.Count, "Track count");
        Check(manifest.Objects[0].Tracks[0].Keyframes.Select(key => key.Frame).SequenceEqual([0, 10]), "Selection origin / unselected key leaked");
        Equal("ease-in-quadratic", manifest.Objects[0].Tracks[0].Keyframes[0].InterpolationType, "Interpolation");
        Equal(3, source.Keyframes["position.x"].Count, "Export changed source");
        var first = Node("Different name");
        var second = Node("Other type");
        first.Keyframes["position.x"] = [new() { Frame = 100, Value = 99f }, new() { Frame = 90, Value = -9f }];
        timeline = FramesTimeline(first, second);
        var result = timeline.ImportKeyframes(path, [first, second], 100);
        Equal(6, result.KeyframesImported, "Broadcast key count");
        Equal(2, result.ObjectsChanged, "Broadcast object count");
        Equal(0, result.Skipped.Count, "Compatible properties skipped");
        Equal(3, first.Keyframes["position.x"].Count, "Existing noncolliding key lost");
        Near(-9, FrameValue(first, "position.x", 90), "Preserve earlier key");
        Near(2, FrameValue(first, "position.x", 100), "Replace collision");
        Near(12, FrameValue(second, "position.x", 110), "Relative spacing");
        Check(timeline.HasSelectedKeyframes, "Imported keys not selected");
        typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, 105);
        typeof(Timeline).GetMethod("ApplyKeyframesAtCurrentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(timeline, null);
        Near(4.5f, first.LocalPosition.x, "Imported easing seek");
        Check(!first.ObjectVisible, "Boolean key value");
        var saved = ProjectSceneSerializer.SerializeObjectForLibrary(first);
        Equal(3, saved.Keyframes["position.x"].Count, "Project/object persistence");
        Equal("instant", first.Keyframes["position.x"].Single(key => key.Frame == 110).InterpolationType, "Instant preserved");
    }

    private static void FramesShaderGraphValues(Fixture f)
    {
        var source = Node("Source rig");
        var sourcePath = Node("Path target");
        source.AddChild(sourcePath);
        var pathNode = ShaderGraph.CreateNode(2, ShaderNodeKind.Path, 0, 0) with { Target = sourcePath.ObjectId };
        var image = MakeGraphImage("embedded.png", [255, 0, 0, 255]);
        var imageNode = ShaderGraph.CreateNode(3, ShaderNodeKind.ImageTexture, 0, 0) with { Image = image };
        var graph = new ShaderGraph
        {
            Enabled = true,
            Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 360, 60), pathNode, imageNode]
        };
        source.SetExplicitMaterialSettings();
        source.MaterialSettings.CustomShader = graph;
        string targetPath = $"shader_graph.{pathNode.AnimationId}.target";
        string imagePath = $"shader_graph.{imageNode.AnimationId}.image";
        source.Keyframes[targetPath] = [new() { Frame = 10, Value = sourcePath.ObjectId }];
        var sourceTimeline = FramesTimeline(source);
        string imageValue = Convert.ToString(sourceTimeline.GetPropertyValue(source, imagePath))!;
        source.Keyframes[imagePath] = [new() { Frame = 12, Value = imageValue }];
        sourceTimeline = FramesTimeline(source);
        SelectFrames(sourceTimeline, (source, targetPath, 10), (source, imagePath, 12));
        string file = f.NewPath(".nxFrames");
        sourceTimeline.ExportSelectedKeyframes(file);
        var saved = NxFramesFile.Read(file);
        Check(saved.Objects.Single().Tracks.Single(track => track.PropertyPath == imagePath)
                  .Keyframes.Single().Value.ValueKind == JsonValueKind.String,
            "Shader Image Texture values export as portable strings");
        Check(saved.Objects.Single().Tracks.Single(track => track.PropertyPath == targetPath)
                  .Keyframes.Single().ReferenceNames?.Last() == "Path target",
            "Shader Path targets export with hierarchy reference names");

        var destination = Node("Different root");
        var destinationPath = Node("Path target");
        destination.AddChild(destinationPath);
        destination.SetExplicitMaterialSettings();
        destination.MaterialSettings.CustomShader = graph with
        {
            Nodes = graph.Nodes.Replace(pathNode, pathNode with { Target = destinationPath.ObjectId })
        };
        var destinationTimeline = FramesTimeline(destination);
        var result = destinationTimeline.ImportKeyframes(file, [destination], 40);
        Equal(2, result.KeyframesImported, "Shader graph string and reference tracks import");
        Equal(destinationPath.ObjectId,
            ((JsonElement)destination.Keyframes[targetPath].Single().Value).GetString(),
            "Shader Path target references remap to the destination hierarchy");
        Equal(imageValue, ((JsonElement)destination.Keyframes[imagePath].Single().Value).GetString(),
            "Embedded Image Texture payload survives frame-file transfer");
        destinationTimeline.SetCurrentFrame(40);
        var evaluated = (ShaderGraph)typeof(SceneObject).GetField("_evaluatedCustomShader",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(destination)!;
        Equal(destinationPath.ObjectId, evaluated.Nodes.Single(node => node.Id == pathNode.Id).Target,
            "Imported Path target evaluates through its remapped keyframe");
        destinationTimeline.SetCurrentFrame(42);
        evaluated = (ShaderGraph)typeof(SceneObject).GetField("_evaluatedCustomShader",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(destination)!;
        Equal(image, evaluated.Nodes.Single(node => node.Id == imageNode.Id).Image,
            "Imported image selection evaluates at its frame");
    }

    private static void FramesMapping(Fixture f)
    {
        var source = Node("Source rig");
        var arm = Node("Arm");
        var light = new LightSceneObject { Name = "Lamp" };
        light.AssignObjectId();
        source.AddChild(arm);
        source.AddChild(light);
        arm.Modifiers = [new() { Type = SceneModifierType.Array }];
        string sourceModifier = $"modifier.{arm.Modifiers[0].Id}.distance";
        arm.Keyframes[sourceModifier] = [new() { Frame = 10, Value = 4f }];
        arm.CopyConstraints = [new() { Type = CopyConstraintType.Position }];
        arm.Keyframes["copy_constraint.0.offset.x"] = [new() { Frame = 10, Value = 3f }];
        arm.Keyframes["copy_constraint.0.target"] = [new() { Frame = 10, Value = light.ObjectId }];
        light.Keyframes["light.energy"] = [new() { Frame = 15, Value = 6f }];
        light.Keyframes["position.y"] = [new() { Frame = 15, Value = 7f }];
        var timeline = FramesTimeline(source);
        timeline.LoadKeyframesForAllObjects([arm, light]);
        SelectFrames(timeline, (arm, sourceModifier, 10), (arm, "copy_constraint.0.offset.x", 10),
            (arm, "copy_constraint.0.target", 10), (light, "light.energy", 15), (light, "position.y", 15));
        string path = f.NewPath(".nxFrames");
        timeline.ExportSelectedKeyframes(path);
        var destination = Node("Destination rig");
        var mappedArm = Node("arm");
        var mappedLamp = Node("Lamp");
        destination.AddChild(mappedArm);
        destination.AddChild(mappedLamp);
        mappedArm.Modifiers = [new() { Type = SceneModifierType.FollowPath }, new() { Type = SceneModifierType.Array }];
        mappedArm.CopyConstraints = [new() { Type = CopyConstraintType.Scale }, new() { Type = CopyConstraintType.Position }];
        timeline = FramesTimeline(destination);
        var result = timeline.ImportKeyframes(path, [destination, mappedArm], 40);
        Equal(4, result.KeyframesImported, "Hierarchy mapped keys");
        Near(4, FrameValue(mappedArm, $"modifier.{mappedArm.Modifiers[1].Id}.distance", 40), "Modifier ID / type mapping");
        Near(3, FrameValue(mappedArm, "copy_constraint.1.offset.x", 40), "Constraint type mapping");
        Equal(mappedLamp.ObjectId, ((JsonElement)mappedArm.Keyframes["copy_constraint.1.target"][0].Value).GetString(), "Reference remap");
        Near(7, FrameValue(mappedLamp, "position.y", 45), "Common property on different object type");
        Check(result.Skipped.Any(message => message.Contains("light.energy", StringComparison.Ordinal)), "Unsupported light channel not reported");
        Check(!mappedLamp.Keyframes.ContainsKey("light.energy"), "Invalid channel created");
        var duplicate = Node("Lamp");
        destination.AddChild(duplicate);
        result = timeline.ImportKeyframes(path, [destination], 60);
        Check(!mappedLamp.Keyframes["position.y"].Any(key => key.Frame == 65), "Ambiguous name matched arbitrarily");
        Check(result.Skipped.Any(message => message.Contains("unambiguous", StringComparison.Ordinal)), "Ambiguity not reported");
        Check(!mappedArm.Keyframes["copy_constraint.1.target"].Any(key => key.Frame == 60), "Ambiguous reference copied original ID");
    }

    private static void FramesAdvancedMapping(Fixture f)
    {
        var source = Node("Face");
        var sourceMesh = new Mesh(null!);
        sourceMesh.ShapeKeys.Add(new() { Name = "Smile" });
        sourceMesh.ShapeKeys.Add(new() { Name = "Blink" });
        source.Visuals.Add(sourceMesh);
        source.Keyframes["shapekey.0.0"] = [new() { Frame = 0, Value = 0.75f }];
        source.Keyframes["rotation.x"] = [new() { Frame = 0, Value = 45f }];
        var timeline = FramesTimeline(source);
        SelectFrames(timeline, (source, "shapekey.0.0", 0), (source, "rotation.x", 0));
        string path = f.NewPath(".nxFrames");
        timeline.ExportSelectedKeyframes(path);
        var target = Node("New face");
        var targetMesh = new Mesh(null!);
        targetMesh.ShapeKeys.Add(new() { Name = "Blink" });
        targetMesh.ShapeKeys.Add(new() { Name = "Smile" });
        target.Visuals.Add(targetMesh);
        target.Keyframes["mirotation.x"] = [new() { Frame = 0, Value = 10f }];
        timeline = FramesTimeline(target);
        var result = timeline.ImportKeyframes(path, [target], 5);
        Equal(1, result.KeyframesImported, "Rotation convention conflict not skipped");
        Near(0.75f, FrameValue(target, "shapekey.0.1", 5), "Shape name remapping after reorder");
        Check(!target.Keyframes.ContainsKey("shapekey.0.0"), "Mapped by shape index instead of name");
        Check(!target.Keyframes.ContainsKey("rotation.x"), "Mixed Euler conventions");
        Equal(1, result.Skipped.Count, "Rotation conflict summary");
        targetMesh.ShapeKeys.Add(new() { Name = "Smile" });
        result = timeline.ImportKeyframes(path, [target], 6);
        Equal(0, result.KeyframesImported, "Ambiguous shape name selected arbitrarily");

        var rig = Node("Original rig");
        var left = Node("Left");
        var right = Node("Right");
        var leftHand = new BoneSceneObject { Name = "Hand" };
        var rightHand = new BoneSceneObject { Name = "Hand" };
        leftHand.AssignObjectId();
        rightHand.AssignObjectId();
        rig.AddChild(left);
        rig.AddChild(right);
        left.AddChild(leftHand);
        right.AddChild(rightHand);
        leftHand.Constraints.Add(new());
        leftHand.Keyframes["constraint.0.ik.influence"] = [new() { Frame = 0, Value = 0.4f }];
        rightHand.Keyframes["position.z"] = [new() { Frame = 3, Value = 2f }];
        timeline = FramesTimeline(rig);
        timeline.LoadKeyframesForAllObjects([leftHand, rightHand]);
        SelectFrames(timeline, (leftHand, "constraint.0.ik.influence", 0), (rightHand, "position.z", 3));
        timeline.ExportSelectedKeyframes(path);
        var newRig = Node("Different root");
        var newLeft = Node("Left");
        var newRight = Node("Right");
        var newLeftHand = new BoneSceneObject { Name = "Hand" };
        var newRightHand = new BoneSceneObject { Name = "Hand" };
        newLeftHand.AssignObjectId();
        newRightHand.AssignObjectId();
        newLeftHand.Constraints.Add(new());
        newRig.AddChild(newRight);
        newRig.AddChild(newLeft);
        newRight.AddChild(newRightHand);
        newLeft.AddChild(newLeftHand);
        timeline = FramesTimeline(newRig);
        result = timeline.ImportKeyframes(path, [newRig], 10);
        Equal(2, result.KeyframesImported, "Repeated hand names not disambiguated by ancestors");
        Near(0.4f, FrameValue(newLeftHand, "constraint.0.ik.influence", 10), "IK property");
        Near(2, FrameValue(newRightHand, "position.z", 13), "Correct repeated-name hand");
        Check(!newLeftHand.Keyframes.ContainsKey("position.z"), "Wrong hand animated");
    }

    private static void FramesValidationHistory(Fixture f)
    {
        var source = Node("Animated");
        source.Keyframes["position.x"] = [new() { Frame = 2, Value = 8f }];
        var timeline = FramesTimeline(source);
        SelectFrames(timeline, (source, "position.x", 2));
        string path = f.NewPath(".nxFrames");
        timeline.ExportSelectedKeyframes(path);
        var destination = Node("Other");
        timeline = FramesTimeline(destination);
        var before = new Dictionary<SceneObject, ProjectSceneObjectEntry>();
        timeline.KeyframesImporting += objects =>
        {
            foreach (var obj in objects) before.Add(obj, ProjectSceneSerializer.CaptureObjectState(obj));
        };
        var hierarchy = new SceneHistoryAction.HierarchyState(timeline.Viewport);
        var project = SceneHistoryAction.ProjectState.Capture(ProjectManager.Instance.Manifest);
        var result = timeline.ImportKeyframes(path, [destination], 3);
        Equal(1, before.Count, "Pre-import history snapshot");
        var action = SceneHistoryAction.Create(before.Select(pair =>
            (pair.Key, pair.Value, ProjectSceneSerializer.CaptureObjectState(pair.Key))), hierarchy, hierarchy, project, project)!;
        Check(action.Apply(timeline.Viewport, null, undo: true), "Import undo failed");
        Check(!destination.Keyframes.ContainsKey("position.x"), "Undo did not restore keys");
        Check(action.Apply(timeline.Viewport, null, undo: false), "Import redo failed");
        Near(8, FrameValue(destination, "position.x", 3), "Redo key");
        before.Clear();
        var manifest = NxFramesFile.Read(path);
        manifest.Objects[0].Tracks[0].Keyframes.Add(new NxFramesKeyframe
        {
            Frame = int.MaxValue, Value = JsonSerializer.SerializeToElement(1f), InterpolationType = "linear"
        });
        NxFramesFile.Write(path, manifest);
        Reject(() => timeline.ImportKeyframes(path, [destination], 1), "Frame overflow accepted");
        Equal(0, before.Count, "Overflow started mutation");
        Equal(1, destination.Keyframes["position.x"].Count, "Overflow partially imported earlier valid key");
        foreach (string content in new[]
                 {
                     "null", "{}", "{\"Format\":\"nxFrames\",\"Version\":2,\"Objects\":[]}",
                     "{\"Format\":\"nxFrames\",\"Version\":1,\"Objects\":[null]}"
                 })
        {
            File.WriteAllText(path, content);
            Reject(() => timeline.ImportKeyframes(path, [destination], 0), "Malformed file accepted");
            Near(8, FrameValue(destination, "position.x", 3), "Malformed file changed keys");
        }
        manifest.Objects[0].Tracks[0].Keyframes[0].Value = JsonSerializer.SerializeToElement(new[] { 1f, 2f });
        string original = File.ReadAllText(path);
        Reject(() => NxFramesFile.Write(path, manifest), "Vector accepted for scalar track");
        Equal(original, File.ReadAllText(path), "Rejected export replaced existing file");
        Check(!Directory.EnumerateFiles(f.Root, "*.tmp").Any(), "Temporary file leaked");
        var text = Node("Text");
        text.ObjectType = "Text Mesh";
        text.Keyframes["text.font"] = [new() { Frame = 0, Value = "minecraftia" }];
        text.Keyframes["material.texture"] = [new() { Frame = 0, Value = f.NewPath(".png") }];
        timeline = FramesTimeline(text);
        SelectFrames(timeline, (text, "text.font", 0), (text, "material.texture", 0));
        timeline.ExportSelectedKeyframes(path);
        var textTarget = Node("Text target");
        textTarget.ObjectType = "Text Mesh";
        timeline = FramesTimeline(textTarget);
        result = timeline.ImportKeyframes(path, [textTarget], 0);
        Equal(1, result.KeyframesImported, "Built-in font skipped");
        Equal("minecraftia", ((JsonElement)textTarget.Keyframes["text.font"][0].Value).GetString(), "Built-in font changed");
        Equal(1, result.Skipped.Count, "Missing asset not reported");
        var invalid = NxFramesFile.Read(path);
        invalid.Objects[0].Tracks[0].Keyframes[0].Frame = -1;
        Reject(() => NxFramesFile.Write(path, invalid), "Negative frame accepted");
        invalid = NxFramesFile.Read(path);
        invalid.Objects[0].Tracks[0].Keyframes.Add(invalid.Objects[0].Tracks[0].Keyframes[0]);
        Reject(() => NxFramesFile.Write(path, invalid), "Duplicate frame accepted");
        using (var oversized = File.Create(path)) oversized.SetLength(32L * 1024 * 1024 + 1);
        Reject(() => NxFramesFile.Read(path), "Oversized file accepted");

        source.Keyframes["position.y"] = [new() { Frame = 2, Value = 4f }];
        timeline = FramesTimeline(source);
        SelectFrames(timeline, (source, "position.x", 2), (source, "position.y", 2));
        timeline.ExportSelectedKeyframes(path);
        var conflict = NxFramesFile.Read(path);
        var otherSource = new NxFramesObject
        {
            NamePath = ["Elsewhere", destination.Name],
            Tracks = [new NxFramesTrack
            {
                PropertyPath = "position.x", MappingKey = "position.x",
                Keyframes = [new() { Frame = 0, Value = JsonSerializer.SerializeToElement(99f), InterpolationType = "linear" }]
            }]
        };
        conflict.Objects[0].NamePath = [destination.Name];
        conflict.Objects.Add(otherSource);
        NxFramesFile.Write(path, conflict);
        timeline = FramesTimeline(destination);
        Reject(() => timeline.ImportKeyframes(path, [destination], 9), "Conflicting source mappings accepted");
        Check(!destination.Keyframes.ContainsKey("position.y"), "Conflicting file partially changed an earlier valid track");
        Check(!destination.Keyframes["position.x"].Any(key => key.Frame == 9), "Conflicting file partially inserted key");
    }

    private static unsafe void FramesInterpolation(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new(1200, 900);
            io.DeltaTime = 0.1f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var first = Node("Easing");
            var second = Node("Other selected object");
            foreach (var obj in new[] { first, second })
                obj.Keyframes["position.x"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 20, Value = 20f }];
            var timeline = FramesTimeline(first, second);
            SelectFrames(timeline, (first, "position.x", 0), (second, "position.x", 0));
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            bool openMenu = true;
            uint itemId = 0;
            string itemLabel = "";
            System.Numerics.Vector2 menuPos = default, menuSize = default;
            void Draw(float x = -100, float y = -100, bool down = false)
            {
                io.AddMousePosEvent(x, y);
                io.AddMouseButtonEvent(0, down);
                ImGui.NewFrame();
                ImGui.Begin("Interpolation test");
                if (openMenu) { ImGui.OpenPopup("Interpolation options"); openMenu = false; }
                ImGui.SetNextWindowPos(new(20, 20), ImGuiCond.Always);
                if (ImGui.BeginPopup("Interpolation options"))
                {
                    typeof(Timeline).GetMethod("RenderInterpolationMenu", flags)!.Invoke(timeline, null);
                    itemId = ImGui.GetID(Localization.DisplayLabel(itemLabel));
                    menuPos = ImGui.GetWindowPos();
                    menuSize = ImGui.GetWindowSize();
                    ImGui.EndPopup();
                }
                typeof(Timeline).GetMethod("RenderBezierEditor", flags)!.Invoke(timeline, null);
                ImGui.End();
                ImGui.Render();
            }
            System.Numerics.Vector2 FindItem(string label)
            {
                itemLabel = label;
                Draw();
                Draw();
                float x = menuPos.X + 40;
                for (float y = menuPos.Y + 4; y < menuPos.Y + menuSize.Y; y += 2)
                {
                    Draw(x, y);
                    if (context.HoveredId == itemId) return new(x, y);
                }
                throw new InvalidOperationException("Interpolation item not reachable: " + label);
            }
            void Click(System.Numerics.Vector2 point)
            {
                Draw(point.X, point.Y, true);
                Draw(point.X, point.Y);
            }
            (string Label, string Curve, float In, float InOut)[] families =
            [
                ("Quadratic", "quad", 0.0625f, 0.125f),
                ("Cubic", "cubic", 0.015625f, 0.0625f),
                ("Quartic", "quart", 0.00390625f, 0.03125f),
                ("Quintic", "quint", 0.0009765625f, 0.015625f),
                ("Sine", "sine", 0.07612047f, 0.14644661f),
                ("Exponential", "expo", 0.005524272f, 0.015625f),
                ("Circular", "circ", 0.03175416f, 0.06698730f),
                ("Elastic", "elastic", -0.005524272f, 0.01196944f),
                ("Back", "back", -0.06413656f, -0.09968185f),
                ("Bounce", "bounce", 0.02734375f, 0.1171875f)
            ];
            foreach (var family in families)
            for (int direction = 0; direction < 3; direction++)
            {
                openMenu = true;
                var point = FindItem(family.Label);
                for (int i = 0; i < 6; i++) Draw(point.X, point.Y);
                ImGuiWindowPtr submenu = default;
                for (int i = 0; i < context.Windows.Size; i++)
                {
                    var window = context.Windows[i];
                    if (window.Active && (window.Flags & ImGuiWindowFlags.ChildMenu) != 0) submenu = window;
                }
                Check(!submenu.IsNull, family.Label + " submenu did not open");
                float rowHeight = ImGui.GetTextLineHeightWithSpacing();
                Click(submenu.Pos + new System.Numerics.Vector2(35,
                    ImGui.GetStyle().WindowPadding.Y + rowHeight * (direction + 0.5f)));
                string type = new[] { "easein", "easeout", "easeinout" }[direction] + family.Curve;
                foreach (var obj in new[] { first, second })
                {
                    Equal(type, obj.Keyframes["position.x"][0].InterpolationType, "Menu updates every selected object");
                    Equal("linear", obj.Keyframes["position.x"][1].InterpolationType, "Unselected key unchanged");
                }
                float t = direction == 1 ? 0.75f : 0.25f;
                float expected = direction == 0 ? family.In : direction == 1 ? 1f - family.In : family.InOut;
                typeof(Timeline).GetField("_currentFrame", flags)!.SetValue(timeline, direction == 1 ? 15 : 5);
                typeof(Timeline).GetMethod("ApplyKeyframesAtCurrentFrame", flags)!.Invoke(timeline, null);
                Check(Math.Abs(first.LocalPosition.x - 20 * expected) < 0.0002f, type + " evaluated curve");
                Near(0, Timeline.ApplyInterpolation(0, type), type + " start");
                Near(1, Timeline.ApplyInterpolation(1, type), type + " end");
                Near(expected, Timeline.ApplyInterpolation(t, type), type + " Mine-imator sample");
                string path = f.NewPath(".nxFrames");
                timeline.ExportSelectedKeyframes(path);
                Equal(type, NxFramesFile.Read(path).Objects[0].Tracks[0].Keyframes[0].InterpolationType,
                    "New interpolation survives frames serialization");
                Equal(type, ProjectSceneSerializer.SerializeObjectForLibrary(first).Keyframes["position.x"][0].InterpolationType,
                    "New interpolation survives object serialization");
            }
            openMenu = true;
            Click(FindItem("Linear"));
            Near(5, first.LocalPosition.x, "Changing interpolation immediately updates the current pose");
            openMenu = true;
            Click(FindItem("Instant"));
            Near(0, first.LocalPosition.x, "Instant holds the previous key");
            openMenu = true;
            Click(FindItem("Auto Ease"));
            foreach (var obj in new[] { first, second })
            {
                Equal("autoease", obj.Keyframes["position.x"][0].InterpolationType, "Auto Ease updates every selected object");
                Equal("linear", obj.Keyframes["position.x"][1].InterpolationType, "Auto Ease leaves unselected keys unchanged");
            }
            Near(3.125f, first.LocalPosition.x, "Auto Ease immediately updates the current pose with smoothstep");
            string autoEasePath = f.NewPath(".nxFrames");
            timeline.ExportSelectedKeyframes(autoEasePath);
            Equal("autoease", NxFramesFile.Read(autoEasePath).Objects[0].Tracks[0].Keyframes[0].InterpolationType,
                "Auto Ease survives frames serialization");
            Equal("autoease", ProjectSceneSerializer.SerializeObjectForLibrary(first).Keyframes["position.x"][0].InterpolationType,
                "Auto Ease survives object serialization");

            var sample = typeof(Timeline).GetMethod("InterpolateKeyframes", flags)!;
            float Sample(List<TimelineKeyframe> keys, int frame) => Convert.ToSingle(sample.Invoke(timeline, [keys, "position.x", frame]));
            var monotonic = new List<TimelineKeyframe>
            {
                new() { Frame = 30, Value = 14f },
                new() { Frame = 0, Value = 0f, InterpolationType = "autoease" },
                new() { Frame = 10, Value = 10f, InterpolationType = "autoease" }
            };
            Near(4.55f, Sample(monotonic, 5), "Unevenly spaced Auto Ease keys use the weighted shared tangent");
            float last = Sample(monotonic, 0);
            for (int frame = 1; frame <= 30; frame++)
            {
                float current = Sample(monotonic, frame);
                Check(current >= last - 0.0001f && current >= -0.0001f && current <= 14.0001f,
                    "Auto Ease remains monotonic and bounded across unordered keys");
                last = current;
            }
            var flat = new List<TimelineKeyframe>
            {
                new() { Frame = 20, Value = 10f },
                new() { Frame = 0, Value = 0f, InterpolationType = "autoease" },
                new() { Frame = 10, Value = 10f, InterpolationType = "autoease" }
            };
            Near(10f, Sample(flat, 15), "Auto Ease holds flat keys without overshoot");
            var reversing = new List<TimelineKeyframe>
            {
                new() { Frame = 20, Value = 0f },
                new() { Frame = 0, Value = 0f, InterpolationType = "autoease" },
                new() { Frame = 10, Value = 10f, InterpolationType = "autoease" }
            };
            Near(5f, Sample(reversing, 5), "Auto Ease flattens at a reversing key");
            Near(10f, Sample(reversing, 10), "Auto Ease preserves a reversing key exactly");
            for (int frame = 0; frame <= 20; frame++)
            {
                float current = Sample(reversing, frame);
                Check(current >= -0.0001f && current <= 10.0001f,
                    "Auto Ease does not overshoot flat or reversing keys");
            }
            var discrete = new List<TimelineKeyframe>
            {
                new() { Frame = 0, Value = 0f, InterpolationType = "autoease" },
                new() { Frame = 10, Value = 1f }
            };
            Near(0f, Convert.ToSingle(sample.Invoke(timeline, [discrete, "visible", 5])),
                "Auto Ease does not interpolate discrete channels");
            float firstSeek = Sample(monotonic, 5);
            _ = Sample(monotonic, 17);
            Near(firstSeek, Sample(monotonic, 5), "Auto Ease is deterministic after seeking backward");
            Near(Timeline.ApplyInterpolation(0.25f, "easeinquad"),
                Timeline.ApplyInterpolation(0.25f, "ease-in-quadratic"), "Legacy quadratic easing preserved");

            openMenu = true;
            Click(FindItem("Bezier..."));
            Equal("autoease", first.Keyframes["position.x"][0].InterpolationType, "Opening Bezier does not mutate keys");
            typeof(Timeline).GetField("_bezierControls", flags)!.SetValue(timeline, new System.Numerics.Vector4(0, 0, 1, 1));
            Draw();
            ImGuiWindowPtr editor = default;
            for (int i = 0; i < context.Windows.Size; i++)
                if (context.Windows[i].Active && (context.Windows[i].Flags & ImGuiWindowFlags.Modal) != 0)
                    editor = context.Windows[i];
            Check(!editor.IsNull, "Bezier editor rendered");
            // Four control rows precede the Apply/Cancel buttons.
            var apply = editor.Pos + new System.Numerics.Vector2(ImGui.GetStyle().WindowPadding.X + 15,
                ImGui.GetFrameHeight() + ImGui.GetStyle().WindowPadding.Y + ImGui.GetFrameHeightWithSpacing() * 4 +
                ImGui.GetFrameHeight() * 0.5f);
            Click(apply);
            Equal("bezier:0,0,1,1", first.Keyframes["position.x"][0].InterpolationType, "Bezier Apply stores controls");
            Equal("bezier:0,0,1,1", second.Keyframes["position.x"][0].InterpolationType, "Bezier updates selection");
            Check(Math.Abs(first.LocalPosition.x - 5) < 0.025f, "Custom Bezier affects timeline evaluation");
            string bezierPath = f.NewPath(".nxFrames");
            timeline.ExportSelectedKeyframes(bezierPath);
            Equal("bezier:0,0,1,1", NxFramesFile.Read(bezierPath).Objects[0].Tracks[0].Keyframes[0].InterpolationType,
                "Bezier controls survive frames serialization");
            openMenu = true;
            Click(FindItem("Bezier..."));
            Equal(new System.Numerics.Vector4(0, 0, 1, 1),
                (System.Numerics.Vector4)typeof(Timeline).GetField("_bezierControls", flags)!.GetValue(timeline)!,
                "Reopening Bezier restores saved controls");
            typeof(Timeline).GetField("_bezierControls", flags)!.SetValue(timeline, new System.Numerics.Vector4(float.NaN, 0, 1, 1));
            Draw();
            Click(apply + new System.Numerics.Vector2(0, ImGui.GetTextLineHeightWithSpacing()));
            Equal("bezier:0,0,1,1", first.Keyframes["position.x"][0].InterpolationType, "Invalid controls cannot be applied");
            typeof(Timeline).GetField("_bezierControls", flags)!.SetValue(timeline, new System.Numerics.Vector4(0.25f, -2, 0.75f, 3));
            Draw();
            // Cancel is next to Apply; cancelling must not commit edited overshoot controls.
            Click(apply + new System.Numerics.Vector2(ImGui.CalcTextSize(Localization.T("text.panel.timeline.apply")).X +
                ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ItemSpacing.X, 0));
            Equal("bezier:0,0,1,1", first.Keyframes["position.x"][0].InterpolationType, "Bezier cancellation preserves keys");
            openMenu = true;
            Click(FindItem("Bezier..."));
            Equal(new System.Numerics.Vector4(0, 0, 1, 1),
                (System.Numerics.Vector4)typeof(Timeline).GetField("_bezierControls", flags)!.GetValue(timeline)!,
                "Cancelled controls are discarded");
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void FramesContextMenu(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1000, 900);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var obj = Node("Context");
            obj.Keyframes["position.x"] = [new() { Frame = 0, Value = 1f }];
            var timeline = FramesTimeline(obj);
            SelectFrames(timeline, (obj, "position.x", 0));
            SelectionManager.Instance.ClearSelection();
            SelectionManager.Instance.SelectObject(obj);
            uint actionId = 0;
            uint hovered = 0;
            string actionLabel = Localization.Label("text.panel.timeline.export_frames", "Export Selected Keyframes (.nxFrames)...");
            System.Numerics.Vector2 popupPos = default, popupSize = default;
            void Draw(float x = -100, float y = -100, bool click = false)
            {
                io.AddMousePosEvent(x, y);
                io.AddMouseButtonEvent(0, click);
                ImGui.NewFrame();
                ImGui.Begin("Frames context");
                ImGui.OpenPopup("##kf_ctx");
                typeof(Timeline).GetMethod("RenderContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(timeline, null);
                if (x < 0) Check(ImGui.IsPopupOpen("##kf_ctx"), "Timeline context menu failed to render");
                if (ImGui.BeginPopup("##kf_ctx"))
                {
                    actionId = ImGui.GetID(actionLabel);
                    popupPos = ImGui.GetWindowPos();
                    popupSize = ImGui.GetWindowSize();
                    ImGui.EndPopup();
                }
                hovered = context.HoveredId;
                ImGui.End();
                ImGui.Render();
            }
            Draw();
            Draw();
            foreach (string key in new[] { "export_frames", "import_frames", "frames_transfer", "frames_exported", "frames_imported", "frames_skipped", "frames_failed" })
                Check(Localization.T("text.panel.timeline." + key) != "text.panel.timeline." + key, "Missing frames localization: " + key);
            Check(!(bool)typeof(Timeline).GetField("_exportFramesPending", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(timeline)!,
                "Drawing context menu started native dialog without a click");
            float actionY = -1;
            float actionX = popupPos.X + Math.Min(100, popupSize.X / 2);
            for (float y = popupPos.Y + 5; y < popupPos.Y + popupSize.Y; y += 3)
            {
                Draw(actionX, y);
                if (hovered == actionId) { actionY = y; break; }
            }
            Check(actionY >= 0, "Export keyframe menu item not reachable");
            Draw(actionX, actionY, click: true);
            Draw(actionX, actionY);
            Check((bool)typeof(Timeline).GetField("_exportFramesPending", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(timeline)!,
                "Export menu click did not schedule transfer");
        }
        finally
        {
            SelectionManager.Instance.ClearSelection();
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }
}
