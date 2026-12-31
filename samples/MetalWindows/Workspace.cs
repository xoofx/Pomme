// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using Pomme;
using static Pomme.AppKit;
using static Pomme.CoreFoundation;
using static Pomme.Foundation;
using static Pomme.ObjCRuntime;

namespace MetalWindows;

// Coordinates the AppKit application, menus, two independent Metal windows and the bounded --check harness.
internal static class Workspace
{
    private const int Phase1TargetFramesPerWindow = 12;
    private const int Phase2TargetFramesPerWindow = 8;
    private const int Phase3ExtraPrimaryFrames = 6;

    internal static void Run(Renderer renderer, bool check)
    {
        if (!NSThread.ClassIsMainThread())
            throw new InvalidOperationException("Run AppKit on the main thread.");

        var app = NSApplication.SharedApplication();
        if (NSScreen.Screens().Count() == 0)
            throw new InvalidOperationException("No WindowServer display.");

        NativeBridge.ResetSessionState();
        var policy = check
            ? NSApplicationActivationPolicy.NSApplicationActivationPolicyAccessory
            : NSApplicationActivationPolicy.NSApplicationActivationPolicyRegular;
        if (!app.SetActivationPolicy(policy))
            throw new InvalidOperationException("Cannot activate AppKit.");

        app.SetAppearance(NSAppearance.AppearanceNamed(NSAppearanceNameDarkAqua));

        NSObject appDelegate = default;
        NSObject target = default;
        NSMenuItem quitItem = default;
        try
        {
            appDelegate = NativeBridge.CreateAppDelegate();
            target = NativeBridge.CreateTarget();
            app.SetDelegate(new NSApplicationDelegateProtocol(appDelegate.Handle));
            quitItem = ConfigureMenu(app, target);
            app.FinishLaunching();

            var (rect1, rect2) = ComputeInitialWindowRects();
            using var primary = new MetalWindow(new WindowSpec(
                Name: "Primary",
                IdPrefix: "metalwindows.primary",
                Title: "MetalWindows — Aurora",
                CanvasLabel: "Primary Aurora Metal viewport",
                CanvasHelp: "Live GPU-rendered aurora ribbons. Click to pulse, press Space to pause or P to cycle palettes.",
                SliderLabel: "Aurora wave modulation",
                Scene: 0u,
                InitialPalette: 0u,
                InitialParam: 0.45,
                InitialContentRect: rect1), renderer, target, check);

            using var secondary = new MetalWindow(new WindowSpec(
                Name: "Secondary",
                IdPrefix: "metalwindows.secondary",
                Title: "MetalWindows — Interference",
                CanvasLabel: "Secondary Interference Metal viewport",
                CanvasHelp: "Live GPU-rendered dual-source interference field. Click to pulse or drag the slider to adjust density.",
                SliderLabel: "Interference density",
                Scene: 1u,
                InitialPalette: 1u,
                InitialParam: 0.55,
                InitialContentRect: rect2), renderer, target, check);

            primary.Show(makeKey: !check);
            secondary.Show(makeKey: false);
            if (!check) app.Activate();

            if (check)
                RunVerificationLoop(app, renderer, primary, secondary);
            else
                RunInteractiveLoop(app, renderer, primary, secondary);
        }
        finally
        {
            if (quitItem.Handle != 0) quitItem.SetTarget(default);
            if (!appDelegate.IsNull) app.SetDelegate(default);
            if (!target.IsNull) objc_release(target);
            if (!appDelegate.IsNull) objc_release(appDelegate);
        }
    }

    private static void RunInteractiveLoop(NSApplication app, Renderer renderer, MetalWindow primary, MetalWindow secondary)
    {
        var clock = Stopwatch.StartNew();
        var lastTick = clock.Elapsed.TotalSeconds;

        while (primary.IsOpen || secondary.IsOpen)
        {
            using var iteration = new AutoreleasePool();
            PumpEvents(app, waitSeconds: 0.008, directTargetWindow: null);
            NativeBridge.DrainPendingActions();
            ThrowIfCallbackFailed(primary, secondary);

            if (NativeBridge.QuitRequested)
            {
                if (primary.IsOpen) primary.Window.PerformClose(default);
                if (secondary.IsOpen) secondary.Window.PerformClose(default);
                PumpEvents(app, waitSeconds: 0.005, directTargetWindow: null);
                break;
            }

            var now = clock.Elapsed.TotalSeconds;
            var dt = (float)Math.Clamp(now - lastTick, 0.001, 0.05);
            lastTick = now;

            if (primary.IsOpen) primary.TryRenderFrame(renderer, dt);
            if (secondary.IsOpen) secondary.TryRenderFrame(renderer, dt);
            app.UpdateWindows();
        }
    }

    private static void RunVerificationLoop(NSApplication app, Renderer renderer, MetalWindow primary, MetalWindow secondary)
    {
        var deadline = Stopwatch.StartNew();
        var maxDuration = TimeSpan.FromSeconds(15);

        void CheckBudget(string stage)
        {
            ThrowIfCallbackFailed(primary, secondary);
            if (deadline.Elapsed > maxDuration)
                throw new TimeoutException($"--check exceeded {maxDuration.TotalSeconds:0}s budget during {stage}.");
        }

        // 1. Validate startup delegate, independent windows, CAMetalLayer binding and accessibility.
        PumpEvents(app, waitSeconds: 0.01, directTargetWindow: null);
        if (NativeBridge.DidFinishLaunchingCount < 1)
            throw new InvalidOperationException("NSApplicationDelegate.applicationDidFinishLaunching: did not fire.");
        if (primary.Window.Handle == secondary.Window.Handle || primary.Window.WindowNumber() == secondary.Window.WindowNumber())
            throw new InvalidOperationException("Expected two distinct NSWindow instances.");
        if (primary.MetalLayer.Handle == secondary.MetalLayer.Handle)
            throw new InvalidOperationException("Expected independent CAMetalLayer instances.");
        if (primary.CanvasView.Layer().Handle != primary.MetalLayer.Handle || secondary.CanvasView.Layer().Handle != secondary.MetalLayer.Handle)
            throw new InvalidOperationException("Canvas views are not hosting their CAMetalLayer.");
        if (!primary.MetalLayer.FramebufferOnly() || !secondary.MetalLayer.FramebufferOnly())
            throw new InvalidOperationException("CAMetalLayer must stay framebufferOnly (no CPU readback).");

        primary.VerifyAccessibilityState("Aurora palette");
        secondary.VerifyAccessibilityState("Ocean palette");

        // 2. Phase 1: sustained multi-window drawable presentation at initial sizes.
        while (primary.SubmittedFrames < Phase1TargetFramesPerWindow
            || secondary.SubmittedFrames < Phase1TargetFramesPerWindow)
        {
            using var pass = new AutoreleasePool();
            CheckBudget("phase 1 presentation");
            PumpEvents(app, waitSeconds: 0.004, directTargetWindow: null);
            NativeBridge.DrainPendingActions();
            primary.TryRenderFrame(renderer, 1f / 60f);
            secondary.TryRenderFrame(renderer, 1f / 60f);
            app.UpdateWindows();
        }

        if (!primary.LastTextureFramebufferOnly || !secondary.LastTextureFramebufferOnly)
            throw new InvalidOperationException("Presented drawable texture was not framebufferOnly.");
        AssertDrawableMatchesExpected(primary, "initial");
        AssertDrawableMatchesExpected(secondary, "initial");
        var initialPrimarySize = (primary.LastTextureWidth, primary.LastTextureHeight);
        var initialSecondarySize = (secondary.LastTextureWidth, secondary.LastTextureHeight);

        // 3. Real native UI actions + posted NSEvents (mouseDown + keyDown through AppKit event queue).
        using (var inputPool = new AutoreleasePool())
        {
            primary.Slider.SetDoubleValue(0.82);
            if (!primary.Slider.SendActionTo(NativeBridge.ControlActionSelector, primary.Slider.Target()))
                throw new InvalidOperationException("Primary slider action rejected.");
            primary.PauseButton.AsNSControl.PerformClick(default);
            primary.PauseButton.AsNSControl.PerformClick(default); // pause then resume
            secondary.PaletteButton.AsNSControl.PerformClick(default);

            var now = NSProcessInfo.ProcessInfo().SystemUptime();
            var clickPoint = new CGPoint { x = 160, y = 200 };
            var mouseDown = NSEvent.MouseEventWithTypeLocationModifierFlagsTimestampWindowNumberContextEventNumberClickCountPressure(
                NSEventType.NSEventTypeLeftMouseDown,
                clickPoint,
                0,
                now,
                primary.Window.WindowNumber(),
                default,
                1,
                1,
                1.0f);
            var keyDown = NSEvent.KeyEventWithTypeLocationModifierFlagsTimestampWindowNumberContextCharactersCharactersIgnoringModifiersIsARepeatKeyCode(
                NSEventType.NSEventTypeKeyDown,
                clickPoint,
                0,
                now + 0.001,
                primary.Window.WindowNumber(),
                default,
                NSString.FromUtf8("p"u8),
                NSString.FromUtf8("p"u8),
                false,
                35);

            var mouseDownSecondary = NSEvent.MouseEventWithTypeLocationModifierFlagsTimestampWindowNumberContextEventNumberClickCountPressure(
                NSEventType.NSEventTypeLeftMouseDown,
                new CGPoint { x = 140, y = 180 },
                0,
                now + 0.002,
                secondary.Window.WindowNumber(),
                default,
                2,
                1,
                1.0f);

            app.PostEventAtStart(mouseDown, false);
            app.PostEventAtStart(keyDown, false);
            app.PostEventAtStart(mouseDownSecondary, false);
            for (var i = 0; i < 6; i++)
            {
                PumpEvents(app, waitSeconds: 0.005, directTargetWindow: primary.Window);
                NativeBridge.DrainPendingActions();
            }
        }

        if (primary.ControlActionCount < 3 || secondary.ControlActionCount < 1)
            throw new InvalidOperationException("Control target/action callbacks did not fire as expected.");
        if (primary.MouseEventCount < 1 || primary.KeyEventCount < 1 || secondary.MouseEventCount < 1)
            throw new InvalidOperationException($"Expected native mouseDown and keyDown responder callbacks (primary mouse={primary.MouseEventCount}, key={primary.KeyEventCount}, secondary mouse={secondary.MouseEventCount}).");
        if (primary.Palette != 1u || secondary.Palette != 2u || Math.Abs(primary.Param - 0.82) > 0.001)
            throw new InvalidOperationException("Window state did not reflect dispatched native input.");

        // 4. Phase 2: live resize of both windows -> verify windowDidResize: + resized drawable textures.
        primary.Window.SetContentSize(new CGSize { width = 640, height = 460 });
        secondary.Window.SetContentSize(new CGSize { width = 540, height = 400 });
        for (var i = 0; i < 4; i++)
        {
            using var resizePool = new AutoreleasePool();
            PumpEvents(app, waitSeconds: 0.005, directTargetWindow: null);
            NativeBridge.DrainPendingActions();
        }
        if (primary.ResizeCount < 1 || secondary.ResizeCount < 1)
            throw new InvalidOperationException($"Expected windowDidResize: callbacks (primary={primary.ResizeCount}, secondary={secondary.ResizeCount}).");

        var primaryAfterPhase1 = primary.SubmittedFrames;
        var secondaryAfterPhase1 = secondary.SubmittedFrames;
        while (primary.SubmittedFrames < primaryAfterPhase1 + Phase2TargetFramesPerWindow
            || secondary.SubmittedFrames < secondaryAfterPhase1 + Phase2TargetFramesPerWindow)
        {
            using var pass = new AutoreleasePool();
            CheckBudget("phase 2 resized presentation");
            PumpEvents(app, waitSeconds: 0.004, directTargetWindow: null);
            NativeBridge.DrainPendingActions();
            primary.TryRenderFrame(renderer, 1f / 60f);
            secondary.TryRenderFrame(renderer, 1f / 60f);
            app.UpdateWindows();
        }

        AssertDrawableMatchesExpected(primary, "resized");
        AssertDrawableMatchesExpected(secondary, "resized");
        if (primary.LastTextureWidth == initialPrimarySize.LastTextureWidth
            || primary.LastTextureHeight == initialPrimarySize.LastTextureHeight
            || secondary.LastTextureWidth == initialSecondarySize.LastTextureWidth
            || secondary.LastTextureHeight == initialSecondarySize.LastTextureHeight)
        {
            throw new InvalidOperationException("CAMetalLayer drawable dimensions did not update in both axes after resize.");
        }
        primary.VerifyAccessibilityState($"Ocean palette, {primary.LastTextureWidth}x{primary.LastTextureHeight} px");
        secondary.VerifyAccessibilityState($"Prism palette, {secondary.LastTextureWidth}x{secondary.LastTextureHeight} px");

        // Presentation notifications and GPU completion are separate events. Check both
        // while the windows are still visible; a compositor may drop individual frames.
        while (primary.PresentationCallbacks == 0 || secondary.PresentationCallbacks == 0)
        {
            using var pass = new AutoreleasePool();
            CheckBudget("drawable notifications");
            PumpEvents(app, waitSeconds: 0.01, directTargetWindow: null);
            ThrowIfCallbackFailed(primary, secondary);
        }

        // 5. Phase 3: close secondary window independently while primary keeps presenting.
        // A control action can be queued in the same event batch as the close.
        var lastPalette = secondary.Palette;
        var control = secondary.PaletteButton.AsNSControl;
        if (!control.SendActionTo(NativeBridge.ControlActionSelector, control.Target()))
            throw new InvalidOperationException("Could not queue the final palette action.");
        secondary.Window.PerformClose(default);
        PumpEvents(app, waitSeconds: 0.01, directTargetWindow: null);
        NativeBridge.DrainPendingActions();
        if (secondary.Palette != lastPalette)
            throw new InvalidOperationException("A queued action changed a closed window.");
        if (secondary.ShouldCloseCount != 1 || secondary.WillCloseCount != 1 || secondary.IsOpen)
            throw new InvalidOperationException("Secondary window did not close cleanly through NSWindowDelegate.");
        if (!primary.IsOpen)
            throw new InvalidOperationException("Primary window closed unexpectedly when secondary window closed.");

        var primaryAfterPhase2 = primary.SubmittedFrames;
        while (primary.SubmittedFrames < primaryAfterPhase2 + Phase3ExtraPrimaryFrames)
        {
            using var pass = new AutoreleasePool();
            CheckBudget("phase 3 single-window continuation");
            PumpEvents(app, waitSeconds: 0.004, directTargetWindow: null);
            NativeBridge.DrainPendingActions();
            primary.TryRenderFrame(renderer, 1f / 60f);
            app.UpdateWindows();
        }

        // 6. Phase 4: close primary window and drain all asynchronous GPU completions.
        primary.Window.PerformClose(default);
        PumpEvents(app, waitSeconds: 0.01, directTargetWindow: null);
        if (primary.ShouldCloseCount != 1 || primary.WillCloseCount != 1 || primary.IsOpen)
            throw new InvalidOperationException("Primary window did not close cleanly through NSWindowDelegate.");

        primary.WaitForInFlightCompletion(TimeSpan.FromSeconds(5));
        secondary.WaitForInFlightCompletion(TimeSpan.FromSeconds(5));
        ThrowIfCallbackFailed(primary, secondary);

        if (primary.CompletedFrames != primary.SubmittedFrames || secondary.CompletedFrames != secondary.SubmittedFrames)
            throw new InvalidOperationException(
                $"GPU completion mismatch (primary {primary.CompletedFrames}/{primary.SubmittedFrames}, secondary {secondary.CompletedFrames}/{secondary.SubmittedFrames}).");
        if (primary.GpuErrors != 0 || secondary.GpuErrors != 0)
            throw new InvalidOperationException($"GPU reported errors (primary={primary.GpuErrors}, secondary={secondary.GpuErrors}).");
        if (primary.DistinctDrawableCount < 2 || secondary.DistinctDrawableCount < 2)
            throw new InvalidOperationException("Expected sustained drawable rotation across multiple drawables.");

        Console.WriteLine(
            $"Verified MetalWindows ({deadline.ElapsedMilliseconds} ms): " +
            $"primary {primary.CompletedFrames} frames ({initialPrimarySize.LastTextureWidth}x{initialPrimarySize.LastTextureHeight}->{primary.LastTextureWidth}x{primary.LastTextureHeight}, {primary.DistinctDrawableCount} drawables), " +
            $"secondary {secondary.CompletedFrames} frames ({initialSecondarySize.LastTextureWidth}x{initialSecondarySize.LastTextureHeight}->{secondary.LastTextureWidth}x{secondary.LastTextureHeight}, {secondary.DistinctDrawableCount} drawables), " +
            $"{primary.PresentationCallbacks + secondary.PresentationCallbacks} presentation callbacks, delegates/events/accessibility/close OK.");
    }

    private static void PumpEvents(NSApplication app, double waitSeconds, NSWindow? directTargetWindow)
    {
        var until = NSDate.DateWithTimeIntervalSinceNow(waitSeconds);
        for (var drained = 0; drained < 16; drained++)
        {
            var evt = app.NextEventMatchingMaskUntilDateInModeDequeue(
                NSEventMask.NSEventMaskAny,
                drained == 0 ? until : NSDate.DistantPast(),
                NSDefaultRunLoopMode,
                true);
            if (evt.Handle == 0) break;

            // In non-activating --check mode, accessory apps have no keyWindow, so route posted
            // key events addressed to our test window directly through NSWindow.sendEvent:.
            if (directTargetWindow is { Handle: not 0 } targetWindow
                && evt.Type() == NSEventType.NSEventTypeKeyDown
                && evt.Window().Handle == targetWindow.Handle
                && !targetWindow.IsKeyWindow())
            {
                targetWindow.SendEvent(evt);
            }
            else
            {
                app.SendEvent(evt);
            }
        }
    }

    private static void ThrowIfCallbackFailed(MetalWindow primary, MetalWindow secondary)
    {
        if (NativeBridge.CallbackException is { } bridgeEx)
            throw new InvalidOperationException("Unhandled exception recorded in native delegate/responder callback.", bridgeEx);
        if (primary.HandlerException is { } primaryEx)
            throw new InvalidOperationException("Unhandled exception recorded in primary Metal handler.", primaryEx);
        if (secondary.HandlerException is { } secondaryEx)
            throw new InvalidOperationException("Unhandled exception recorded in secondary Metal handler.", secondaryEx);
    }

    private static void AssertDrawableMatchesExpected(MetalWindow window, string stage)
    {
        var expectedW = (nuint)Math.Round(window.ExpectedDrawableSize.width);
        var expectedH = (nuint)Math.Round(window.ExpectedDrawableSize.height);
        if (window.LastTextureWidth != expectedW || window.LastTextureHeight != expectedH)
        {
            throw new InvalidOperationException(
                $"{window.Name} ({stage}): drawable texture {window.LastTextureWidth}x{window.LastTextureHeight} != expected {expectedW}x{expectedH} (@{window.BackingScale:0.#}x).");
        }
    }

    private static NSMenuItem ConfigureMenu(NSApplication app, NSObject target)
    {
        var mainMenu = CreateAutoreleasedMenu("MetalWindows"u8);
        var appMenu = CreateAutoreleasedMenu("MetalWindows"u8);
        var empty = NSString.FromUtf8(""u8);
        mainMenu.AddItemWithTitleActionKeyEquivalent(empty, default, empty).SetSubmenu(appMenu);

        var closeItem = appMenu.AddItemWithTitleActionKeyEquivalent(
            NSString.FromUtf8("Close Window"u8),
            NSSelectorFromString(NSString.FromUtf8("performClose:"u8)),
            NSString.FromUtf8("w"u8));
        closeItem.SetTarget(default);

        var quitItem = appMenu.AddItemWithTitleActionKeyEquivalent(
            NSString.FromUtf8("Quit MetalWindows"u8),
            NativeBridge.QuitAllActionSelector,
            NSString.FromUtf8("q"u8));
        quitItem.SetTarget(target);

        app.SetMainMenu(mainMenu);
        return quitItem;
    }

    private static NSMenu CreateAutoreleasedMenu(ReadOnlySpan<byte> title)
    {
        var menu = NSMenu.Alloc().InitWithTitle(NSString.FromUtf8(title));
        objc_autorelease(menu);
        return menu;
    }

    private static (CGRect Primary, CGRect Secondary) ComputeInitialWindowRects()
    {
        var screen = NSScreen.MainScreen();
        if (screen.Handle == 0)
        {
            return (
                new CGRect(80, 200, 520, 380),
                new CGRect(630, 200, 460, 340));
        }

        var visible = screen.VisibleFrame();
        const double w1 = 520, h1 = 380;
        const double w2 = 460, h2 = 340;
        const double gap = 28;
        var totalWidth = w1 + gap + w2;
        var startX = visible.origin.x + Math.Max(20, (visible.size.width - totalWidth) * 0.5);
        var centerY = visible.origin.y + Math.Max(40, (visible.size.height - h1) * 0.5);
        return (
            new CGRect(startX, centerY, w1, h1),
            new CGRect(startX + w1 + gap, centerY + (h1 - h2) * 0.5, w2, h2));
    }
}
