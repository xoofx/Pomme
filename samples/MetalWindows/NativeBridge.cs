// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using Pomme;
using static Pomme.AppKit;
using static Pomme.CoreFoundation;
using static Pomme.Foundation;
using static Pomme.ObjCRuntime;

namespace MetalWindows;

// Registers real Objective-C delegate, target/action and NSView responder subclasses once per process.
// Every [UnmanagedCallersOnly] entry point catches all managed exceptions so nothing ever unwinds
// through native AppKit or Objective-C frames.
internal static unsafe class NativeBridge
{
    private static bool s_registered;
    private static ObjCClass s_appDelegateClass;
    private static ObjCClass s_windowDelegateClass;
    private static ObjCClass s_targetClass;
    private static ObjCClass s_canvasViewClass;

    internal static ObjCSelector ControlActionSelector { get; private set; }
    internal static ObjCSelector QuitAllActionSelector { get; private set; }

    private static readonly Dictionary<nint, MetalWindow> s_windowsByWindowHandle = [];
    private static readonly Dictionary<nint, MetalWindow> s_windowsByCanvasHandle = [];
    private static readonly Dictionary<nint, Action> s_controlActions = [];
    private static readonly Queue<Action> s_pendingActions = [];

    private static Exception? s_callbackException;
    private static int s_didFinishLaunchingCount;
    private static int s_shouldTerminateAfterLastClosedCount;
    private static bool s_quitRequested;

    internal static Exception? CallbackException => Volatile.Read(ref s_callbackException);
    internal static int DidFinishLaunchingCount => Volatile.Read(ref s_didFinishLaunchingCount);
    internal static int ShouldTerminateAfterLastClosedCount => Volatile.Read(ref s_shouldTerminateAfterLastClosedCount);
    internal static bool QuitRequested => Volatile.Read(ref s_quitRequested);

    internal static void ResetSessionState()
    {
        s_windowsByWindowHandle.Clear();
        s_windowsByCanvasHandle.Clear();
        s_controlActions.Clear();
        s_pendingActions.Clear();
        Volatile.Write(ref s_callbackException, null);
        Volatile.Write(ref s_didFinishLaunchingCount, 0);
        Volatile.Write(ref s_shouldTerminateAfterLastClosedCount, 0);
        Volatile.Write(ref s_quitRequested, false);
    }

    internal static void RecordException(Exception ex) =>
        Interlocked.CompareExchange(ref s_callbackException, ex, null);

    internal static void EnsureRegistered()
    {
        if (s_registered) return;

        ControlActionSelector = NSSelectorFromString(NSString.FromUtf8("handleControl:"u8));
        QuitAllActionSelector = NSSelectorFromString(NSString.FromUtf8("quitAll:"u8));

        s_appDelegateClass = RegisterAppDelegateClass();
        s_windowDelegateClass = RegisterWindowDelegateClass();
        s_targetClass = RegisterTargetClass();
        s_canvasViewClass = RegisterCanvasViewClass();
        s_registered = true;
    }

    internal static NSObject CreateAppDelegate()
    {
        EnsureRegistered();
        var instance = new NSObject(objc_alloc(s_appDelegateClass).Handle).Init();
        if (instance.Handle == 0) throw new InvalidOperationException("App delegate allocation failed.");
        return instance;
    }

    internal static NSObject CreateWindowDelegate()
    {
        EnsureRegistered();
        var instance = new NSObject(objc_alloc(s_windowDelegateClass).Handle).Init();
        if (instance.Handle == 0) throw new InvalidOperationException("Window delegate allocation failed.");
        return instance;
    }

    internal static NSObject CreateTarget()
    {
        EnsureRegistered();
        var instance = new NSObject(objc_alloc(s_targetClass).Handle).Init();
        if (instance.Handle == 0) throw new InvalidOperationException("Target allocation failed.");
        return instance;
    }

    internal static NSView CreateCanvasView(CGRect frame)
    {
        EnsureRegistered();
        var view = new NSView(objc_alloc(s_canvasViewClass).Handle).InitWithFrame(frame);
        if (view.Handle == 0) throw new InvalidOperationException("Canvas view allocation failed.");
        return view;
    }

    internal static void RegisterWindow(MetalWindow window, nint windowHandle, nint canvasHandle)
    {
        s_windowsByWindowHandle[windowHandle] = window;
        s_windowsByCanvasHandle[canvasHandle] = window;
    }

    internal static void RegisterControlAction(nint controlHandle, Action handler) =>
        s_controlActions[controlHandle] = handler;

    internal static void UnregisterWindow(nint windowHandle, nint canvasHandle, ReadOnlySpan<nint> controlHandles)
    {
        s_windowsByWindowHandle.Remove(windowHandle);
        s_windowsByCanvasHandle.Remove(canvasHandle);
        foreach (var handle in controlHandles)
            s_controlActions.Remove(handle);
    }

    // Drain queued work on the managed main loop after native callbacks return.
    internal static void DrainPendingActions()
    {
        while (s_pendingActions.Count > 0)
        {
            var action = s_pendingActions.Dequeue();
            action();
        }
    }

    private static ObjCClass RegisterAppDelegateClass()
    {
        ObjCClass type;
        fixed (byte* name = "PommeMetalWindowsAppDelegate"u8)
            type = objc_allocateClassPair(NSObject.ClassStatic, (sbyte*)name, 0);
        if (type.Handle == 0) throw new InvalidOperationException("App delegate class allocation failed.");
        try
        {
            AddVoidObjectMethod(type, "applicationDidFinishLaunching:"u8, &OnApplicationDidFinishLaunching);
            AddBoolObjectMethod(type, "applicationShouldTerminateAfterLastWindowClosed:"u8, &OnApplicationShouldTerminateAfterLastWindowClosed);
            if (!class_addProtocol(type, NSApplicationDelegateProtocol.Protocol))
                throw new InvalidOperationException("Failed to add NSApplicationDelegate protocol.");
            objc_registerClassPair(type);
            return type;
        }
        catch
        {
            objc_disposeClassPair(type);
            throw;
        }
    }

    private static ObjCClass RegisterWindowDelegateClass()
    {
        ObjCClass type;
        fixed (byte* name = "PommeMetalWindowsWindowDelegate"u8)
            type = objc_allocateClassPair(NSObject.ClassStatic, (sbyte*)name, 0);
        if (type.Handle == 0) throw new InvalidOperationException("Window delegate class allocation failed.");
        try
        {
            AddBoolObjectMethod(type, "windowShouldClose:"u8, &OnWindowShouldClose);
            AddVoidObjectMethod(type, "windowWillClose:"u8, &OnWindowWillClose);
            AddVoidObjectMethod(type, "windowDidResize:"u8, &OnWindowDidResize);
            AddVoidObjectMethod(type, "windowDidBecomeKey:"u8, &OnWindowDidBecomeKey);
            AddVoidObjectMethod(type, "windowDidResignKey:"u8, &OnWindowDidResignKey);
            AddVoidObjectMethod(type, "windowDidChangeBackingProperties:"u8, &OnWindowDidChangeBackingProperties);
            if (!class_addProtocol(type, NSWindowDelegateProtocol.Protocol))
                throw new InvalidOperationException("Failed to add NSWindowDelegate protocol.");
            objc_registerClassPair(type);
            return type;
        }
        catch
        {
            objc_disposeClassPair(type);
            throw;
        }
    }

    private static ObjCClass RegisterTargetClass()
    {
        ObjCClass type;
        fixed (byte* name = "PommeMetalWindowsTarget"u8)
            type = objc_allocateClassPair(NSObject.ClassStatic, (sbyte*)name, 0);
        if (type.Handle == 0) throw new InvalidOperationException("Target class allocation failed.");
        try
        {
            AddVoidObjectMethod(type, "handleControl:"u8, &OnHandleControl);
            AddVoidObjectMethod(type, "quitAll:"u8, &OnQuitAll);
            objc_registerClassPair(type);
            return type;
        }
        catch
        {
            objc_disposeClassPair(type);
            throw;
        }
    }

    private static ObjCClass RegisterCanvasViewClass()
    {
        ObjCClass type;
        fixed (byte* name = "PommeMetalWindowsCanvasView"u8)
            type = objc_allocateClassPair(NSView.ClassStatic, (sbyte*)name, 0);
        if (type.Handle == 0) throw new InvalidOperationException("Canvas view class allocation failed.");
        try
        {
            AddBoolNoArgMethod(type, "acceptsFirstResponder"u8, &OnAcceptsFirstResponder);
            AddBoolObjectMethod(type, "acceptsFirstMouse:"u8, &OnAcceptsFirstMouse);
            AddVoidObjectMethod(type, "keyDown:"u8, &OnCanvasKeyDown);
            AddVoidObjectMethod(type, "mouseDown:"u8, &OnCanvasMouseDown);
            objc_registerClassPair(type);
            return type;
        }
        catch
        {
            objc_disposeClassPair(type);
            throw;
        }
    }

    private static void AddVoidObjectMethod(
        ObjCClass type, ReadOnlySpan<byte> selectorUtf8, delegate* unmanaged<nint, nint, nint, void> impl)
    {
        var selector = NSSelectorFromString(NSString.FromUtf8(selectorUtf8));
        fixed (byte* encoding = "v@:@"u8)
        {
            if (!class_addMethod(type, selector, impl, (sbyte*)encoding))
                throw new InvalidOperationException("Failed to register void Objective-C method.");
        }
    }

    private static void AddBoolObjectMethod(
        ObjCClass type, ReadOnlySpan<byte> selectorUtf8, delegate* unmanaged<nint, nint, nint, byte> impl)
    {
        var selector = NSSelectorFromString(NSString.FromUtf8(selectorUtf8));
        fixed (byte* encoding = "B@:@"u8)
        {
            if (!class_addMethod(type, selector, impl, (sbyte*)encoding))
                throw new InvalidOperationException("Failed to register BOOL Objective-C method.");
        }
    }

    private static void AddBoolNoArgMethod(
        ObjCClass type, ReadOnlySpan<byte> selectorUtf8, delegate* unmanaged<nint, nint, byte> impl)
    {
        var selector = NSSelectorFromString(NSString.FromUtf8(selectorUtf8));
        fixed (byte* encoding = "B@:"u8)
        {
            if (!class_addMethod(type, selector, impl, (sbyte*)encoding))
                throw new InvalidOperationException("Failed to register BOOL property method.");
        }
    }

    private static MetalWindow? ResolveWindowFromNotification(nint notificationHandle)
    {
        if (notificationHandle == 0) return null;
        var sender = new NSNotification(notificationHandle).Object().Handle;
        return s_windowsByWindowHandle.TryGetValue(sender, out var window) ? window : null;
    }

    [UnmanagedCallersOnly]
    private static void OnApplicationDidFinishLaunching(nint self, nint selector, nint notification)
    {
        try
        {
            Interlocked.Increment(ref s_didFinishLaunchingCount);
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    // Return NO (0) so AppKit does not call exit() behind our managed cleanup loop.
    [UnmanagedCallersOnly]
    private static byte OnApplicationShouldTerminateAfterLastWindowClosed(nint self, nint selector, nint app)
    {
        try
        {
            Interlocked.Increment(ref s_shouldTerminateAfterLastClosedCount);
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
        return 0;
    }

    [UnmanagedCallersOnly]
    private static byte OnWindowShouldClose(nint self, nint selector, nint windowHandle)
    {
        try
        {
            if (s_windowsByWindowHandle.TryGetValue(windowHandle, out var window))
                window.NotifyShouldClose();
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void OnWindowWillClose(nint self, nint selector, nint notification)
    {
        try
        {
            ResolveWindowFromNotification(notification)?.NotifyWillClose();
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnWindowDidResize(nint self, nint selector, nint notification)
    {
        try
        {
            ResolveWindowFromNotification(notification)?.NotifyDidResize();
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnWindowDidBecomeKey(nint self, nint selector, nint notification)
    {
        try
        {
            ResolveWindowFromNotification(notification)?.NotifyKeyChanged(true);
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnWindowDidResignKey(nint self, nint selector, nint notification)
    {
        try
        {
            ResolveWindowFromNotification(notification)?.NotifyKeyChanged(false);
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnWindowDidChangeBackingProperties(nint self, nint selector, nint notification)
    {
        try
        {
            ResolveWindowFromNotification(notification)?.NotifyBackingPropertiesChanged();
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnHandleControl(nint self, nint selector, nint sender)
    {
        try
        {
            if (s_controlActions.TryGetValue(sender, out var handler))
                s_pendingActions.Enqueue(handler);
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnQuitAll(nint self, nint selector, nint sender)
    {
        try
        {
            Volatile.Write(ref s_quitRequested, true);
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static byte OnAcceptsFirstResponder(nint self, nint selector) => 1;

    [UnmanagedCallersOnly]
    private static byte OnAcceptsFirstMouse(nint self, nint selector, nint eventHandle) => 1;

    [UnmanagedCallersOnly]
    private static void OnCanvasKeyDown(nint self, nint selector, nint eventHandle)
    {
        try
        {
            if (eventHandle == 0 || !s_windowsByCanvasHandle.TryGetValue(self, out var window))
                return;
            using var pool = new AutoreleasePool();
            var chars = new NSEvent(eventHandle).CharactersIgnoringModifiers().ToString();
            var key = chars.Length > 0 ? char.ToLowerInvariant(chars[0]) : '\0';
            s_pendingActions.Enqueue(() => window.HandleCanvasKey(key));
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnCanvasMouseDown(nint self, nint selector, nint eventHandle)
    {
        try
        {
            if (eventHandle == 0 || !s_windowsByCanvasHandle.TryGetValue(self, out var window))
                return;
            using var pool = new AutoreleasePool();
            var evt = new NSEvent(eventHandle);
            var location = evt.LocationInWindow();
            var view = new NSView(self);
            var local = view.ConvertPointFromView(location, default);
            var bounds = view.Bounds();
            var nx = bounds.size.width > 0 ? (float)Math.Clamp(local.x / bounds.size.width, 0.0, 1.0) : 0.5f;
            var ny = bounds.size.height > 0 ? (float)Math.Clamp(local.y / bounds.size.height, 0.0, 1.0) : 0.5f;
            s_pendingActions.Enqueue(() => window.HandleCanvasClick(nx, ny));
        }
        catch (Exception ex)
        {
            RecordException(ex);
        }
    }
}
