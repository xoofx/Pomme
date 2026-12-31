// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using Pomme;
using static Pomme.AppKit;
using static Pomme.CoreFoundation;
using static Pomme.Foundation;
using static Pomme.ObjCRuntime;
using static Pomme.AppKit.NSWindowStyleMask;

namespace Solstice;

// A single AppKit window. All UI state and target/action callbacks live on the main thread.
internal static class Studio
{
    private static nint s_sender;

    internal static void Run(Landscape scene, bool check, string? previewPath)
    {
        if (!NSThread.ClassIsMainThread()) throw new InvalidOperationException("Run AppKit on the main thread.");
        var app = NSApplication.SharedApplication();
        if (NSScreen.Screens().Count() == 0) throw new InvalidOperationException("No WindowServer display.");
        var policy = check ? NSApplicationActivationPolicy.NSApplicationActivationPolicyAccessory
                           : NSApplicationActivationPolicy.NSApplicationActivationPolicyRegular;
        if (!app.SetActivationPolicy(policy)) throw new InvalidOperationException("Cannot activate AppKit.");
        app.SetAppearance(NSAppearance.AppearanceNamed(NSAppearanceNameDarkAqua));
        app.FinishLaunching();

        const NSWindowStyleMask style = NSWindowStyleMaskTitled | NSWindowStyleMaskClosable;
        var allocated = new NSWindow(objc_alloc(NSWindow.ClassStatic).Handle);
        var window = allocated.InitWithContentRectStyleMaskBackingDefer(Rect(0, 0, 816, 548),
            style, NSBackingStoreType.NSBackingStoreBuffered, false);
        if (window.Handle == 0) throw new InvalidOperationException("Window initialization failed.");
        // We release the owned window ourselves, even when the user clicks its close button.
        window.SetReleasedWhenClosed(false);
        try
        {
            window.SetTitle(NSString.FromUtf8("Solstice"u8));
            window.SetTitleVisibility(NSWindowTitleVisibility.NSWindowTitleHidden);
            window.SetTitlebarAppearsTransparent(true);
            window.SetTitlebarSeparatorStyle(NSTitlebarSeparatorStyle.NSTitlebarSeparatorStyleNone);
            window.SetMovableByWindowBackground(true);
            window.Center();
            if (check) window.SetAnimationBehavior(NSWindowAnimationBehavior.NSWindowAnimationBehaviorNone);

            var action = NSSelectorFromString(NSString.FromUtf8("updateLandscape:"u8));
            var target = CreateTarget(action);
            try
            {
                Show(app, window, scene, target, action, check, previewPath);
            }
            finally
            {
                objc_release(target);
            }
        }
        finally
        {
            if (window.IsVisible()) window.Close();
            objc_release(window);
        }
    }

    private static void Show(NSApplication app, NSWindow window, Landscape scene,
        NSObject target, ObjCSelector action, bool check, string? previewPath)
    {
        var content = window.ContentView();
        var backdrop = NSColor.ColorWithSRGBRedGreenBlueAlpha(0.095, 0.105, 0.145, 1);
        window.SetBackgroundColor(backdrop);
        content.SetWantsLayer(true);
        unsafe { content.Layer().SetBackgroundColor(backdrop.CGColor()); }
        Label(content, "Solstice"u8, Rect(24, 495, 250, 40), NSFont.BoldSystemFontOfSize(30), NSColor.LabelColor());
        Label(content, "PROCEDURAL LANDSCAPES    /    METAL"u8, Rect(27, 473, 380, 19),
            NSFont.MonospacedSystemFontOfSizeWeight(11, 0.2), NSColor.SecondaryLabelColor());
        var mode = Label(content, "Golden hour"u8, Rect(560, 485, 230, 28),
            NSFont.SystemFontOfSizeWeight(17, 0.25), NSColor.LabelColor());
        mode.SetAlignment(NSTextAlignment.NSTextAlignmentRight);

        var picture = NSImageView.ImageViewWithImage(scene.Preview());
        var view = picture.AsNSControl.AsNSView;
        view.SetFrame(Rect(24, 75, 768, 384));
        view.SetWantsLayer(true);
        view.Layer().SetCornerRadius(15);
        view.Layer().SetMasksToBounds(true);
        content.AddSubview(view);

        Label(content, "Sun position"u8, Rect(27, 26, 110, 22), NSFont.SystemFontOfSize(14), NSColor.LabelColor());
        var slider = NSSlider.SliderWithValueMinValueMaxValueTargetAction(0.66, 0.12, 0.88, target, action).AsNSControl;
        slider.SetContinuous(true);
        slider.AsNSView.SetFrame(Rect(128, 24, 365, 26));
        content.AddSubview(slider.AsNSView);
        var reset = NSButton.ButtonWithTitleTargetAction(NSString.FromUtf8("Reset"u8), target, action);
        reset.AsNSControl.AsNSView.SetFrame(Rect(526, 18, 106, 38));
        content.AddSubview(reset.AsNSControl.AsNSView);
        var toggle = NSButton.ButtonWithTitleTargetAction(NSString.FromUtf8("Switch to dusk"u8), target, action);
        toggle.AsNSControl.AsNSView.SetFrame(Rect(633, 18, 164, 38));
        toggle.SetBezelColor(NSColor.ColorWithSRGBRedGreenBlueAlpha(0.35, 0.33, 0.8, 1));
        toggle.SetKeyEquivalent(NSString.FromUtf8("\r"u8));
        content.AddSubview(toggle.AsNSControl.AsNSView);

        var menu = Menu("Solstice"u8);
        var appMenu = Menu("Solstice"u8);
        var empty = NSString.FromUtf8(""u8);
        menu.AddItemWithTitleActionKeyEquivalent(empty, default, empty).SetSubmenu(appMenu);
        var close = appMenu.AddItemWithTitleActionKeyEquivalent(NSString.FromUtf8("Quit Solstice"u8),
            NSSelectorFromString(NSString.FromUtf8("performClose:"u8)), NSString.FromUtf8("q"u8));
        close.SetTarget(window);
        app.SetMainMenu(menu);
        if (check) window.OrderFront(default);
        else
        {
            window.MakeKeyAndOrderFront(default);
            app.Activate();
        }

        var initialSky = scene.SkyPixel;
        bool night = false;
        int frames = 1;
        while (window.IsVisible())
        {
            // Drain temporary event and image objects on every pass, never across an await.
            using var iteration = new AutoreleasePool();
            var until = NSDate.DateWithTimeIntervalSinceNow(check ? 0.01 : 0.25);
            var evt = app.NextEventMatchingMaskUntilDateInModeDequeue(NSEventMask.NSEventMaskAny, until, NSDefaultRunLoopMode, true);
            if (evt.Handle != 0) app.SendEvent(evt);
            if (!window.IsVisible()) break;

            if (check)
            {
                // Exercise actual target/action dispatch, not a call to the managed callback.
                switch (frames)
                {
                    case 1:
                        slider.SetDoubleValue(0.25);
                        if (!slider.SendActionTo(action, target)) throw new InvalidOperationException("Slider action rejected.");
                        break;
                    case 2: toggle.AsNSControl.PerformClick(default); break;
                    case 3: reset.AsNSControl.PerformClick(default); break;
                    case 4:
                        if (night || scene.SkyPixel != initialSky || Math.Abs(slider.DoubleValue() - 0.66) > 0.001 ||
                            mode.StringValue().ToString() != "Golden hour" || content.Subviews().Count() != 8 ||
                            window.WindowNumber() <= 0 || view.Layer().Handle == 0 || picture.Image().Handle == 0)
                            throw new InvalidOperationException("AppKit state did not match the rendered controls.");
                        if (previewPath != null) SavePreview(content, previewPath);
                        window.PerformClose(default);
                        break;
                }
                if (!window.IsVisible()) break;
                if (s_sender == 0) throw new InvalidOperationException("No target/action callback.");
            }

            // Do the rendering on the managed side, after returning from the native callback.
            var sender = s_sender;
            s_sender = 0;
            if (sender != 0)
            {
                if (sender == toggle.Handle) night = !night;
                else if (sender == reset.Handle)
                {
                    night = false;
                    slider.SetDoubleValue(0.66);
                }
                else if (sender != slider.Handle) throw new InvalidOperationException("Unexpected action sender.");

                scene.Render((float)slider.DoubleValue(), night);
                picture.SetImage(scene.Preview());
                mode.SetStringValue(NSString.FromUtf8(night ? "Blue hour"u8 : "Golden hour"u8));
                toggle.SetTitle(NSString.FromUtf8(night ? "Switch to dawn"u8 : "Switch to dusk"u8));
                frames++;
                if (check && frames == 3 && (!night || scene.SkyPixel == initialSky || mode.StringValue().ToString() != "Blue hour"))
                    throw new InvalidOperationException("Palette did not change.");
            }
            app.UpdateWindows();
            if (check) window.Display();
        }
        if (check)
        {
            if (frames != 4 || window.IsVisible()) throw new InvalidOperationException("Window verification failed.");
            Console.WriteLine("Verified AppKit window, layer, slider, palette, reset and close.");
        }
    }

    // Capture only our own view hierarchy. No screen recording permission is needed.
    private static unsafe void SavePreview(NSView content, string path)
    {
        var bounds = content.Bounds();
        var bitmap = content.BitmapImageRepForCachingDisplayInRect(bounds);
        if (bitmap.Handle == 0) throw new InvalidOperationException("AppKit could not allocate a bitmap.");
        content.CacheDisplayInRectToBitmapImageRep(bounds, bitmap);
        var png = bitmap.RepresentationUsingTypeProperties(NSBitmapImageFileType.NSBitmapImageFileTypePNG, NSDictionary.Dictionary());
        if (png.Length() == 0) throw new InvalidOperationException("AppKit did not produce a preview.");
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        output.Write(new ReadOnlySpan<byte>(png.Bytes(), checked((int)png.Length())));
    }

    private static NSMenu Menu(ReadOnlySpan<byte> title)
    {
        var menu = new NSMenu(objc_alloc(NSMenu.ClassStatic).Handle).InitWithTitle(NSString.FromUtf8(title));
        objc_autorelease(menu);
        return menu;
    }

    private static NSControl Label(NSView parent, ReadOnlySpan<byte> title, CGRect frame, NSFont font, NSColor color)
    {
        var label = NSTextField.LabelWithString(NSString.FromUtf8(title));
        label.SetTextColor(color);
        var control = label.AsNSControl;
        control.SetFont(font);
        control.AsNSView.SetFrame(frame);
        parent.AddSubview(control.AsNSView);
        return control;
    }

    private static CGRect Rect(double x, double y, double width, double height) =>
        new() { origin = new() { x = x, y = y }, size = new() { width = width, height = height } };

    private static unsafe NSObject CreateTarget(ObjCSelector action)
    {
        // AppKit does not own its target. Register the class for the process lifetime
        // and keep one owned instance alive until the window closes.
        ObjCClass type;
        fixed (byte* name = "PommeSolsticeTarget"u8)
            type = objc_allocateClassPair(NSObject.ClassStatic, (sbyte*)name, 0);
        if (type.Handle == 0) throw new InvalidOperationException("Target class allocation failed.");
        delegate* unmanaged<nint, nint, nint, void> callback = &UpdateLandscape;
        fixed (byte* encoding = "v@:@"u8)
        {
            if (!class_addMethod(type, action, callback, (sbyte*)encoding))
            {
                objc_disposeClassPair(type);
                throw new InvalidOperationException("Target registration failed.");
            }
        }
        objc_registerClassPair(type);
        var target = new NSObject(objc_alloc(type).Handle).Init();
        if (target.Handle == 0) throw new InvalidOperationException("Target allocation failed.");
        return target;
    }

    [UnmanagedCallersOnly]
    private static void UpdateLandscape(nint self, nint selector, nint sender) => s_sender = sender;
}
