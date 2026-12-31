// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using Pomme;
using static Pomme.AppKit;
using static Pomme.AppKit.NSWindowStyleMask;
using static Pomme.CoreFoundation;
using static Pomme.Foundation;
using static Pomme.Metal;
using static Pomme.ObjCRuntime;
using static Pomme.QuartzCore;

namespace MetalWindows;

internal readonly record struct WindowSpec(
    string Name,
    string IdPrefix,
    string Title,
    string CanvasLabel,
    string CanvasHelp,
    string SliderLabel,
    uint Scene,
    uint InitialPalette,
    double InitialParam,
    CGRect InitialContentRect);

// One independent resizable AppKit window with its own CAMetalLayer, native delegate,
// accessibility metadata, controls and asynchronous GPU frame pacing.
internal sealed class MetalWindow : IDisposable
{
    private const int MaxInFlightFrames = 3;
    private const double ToolbarHeight = 56;
    private static readonly string[] s_paletteNames = ["Aurora", "Ocean", "Prism"];

    private readonly WindowSpec _spec;
    private readonly NSWindow _window;
    private readonly NSObject _windowDelegate;
    private readonly NSView _canvasView;
    private readonly CAMetalLayer _metalLayer;
    private readonly NSControl _slider;
    private readonly NSButton _pauseButton;
    private readonly NSButton _paletteButton;
    private readonly NSControl _statusLabel;
    private readonly nint[] _registeredControlHandles;
    private readonly SemaphoreSlim _inFlight = new(MaxInFlightFrames, MaxInFlightFrames);
    private readonly MTLCommandBufferHandler _completedHandler;
    private readonly HashSet<nuint> _seenDrawableIds = [];

    private double _param;
    private uint _palette;
    private bool _paused;
    private bool _closed;
    private bool _resizePending = true;
    private float _phase;
    private float _focusX = 0.5f;
    private float _focusY = 0.5f;
    private float _pulse;
    private double _backingScale = 1.0;
    private CGSize _drawableSize;
    private bool _disposed;
    private readonly MTLDrawablePresentedHandler _presentedHandler;

    // Cross-thread completion telemetry (updated from Metal's completion handler thread).
    private long _submittedFrames;
    private long _presentationCallbacks;
    private long _completedFrames;
    private long _gpuErrors;
    private int _inFlightCount;
    private double _lastGpuMilliseconds;

    // Main-thread delegate, responder and presentation telemetry.
    internal int ShouldCloseCount { get; private set; }
    internal int WillCloseCount { get; private set; }
    internal int ResizeCount { get; private set; }
    internal int BackingChangeCount { get; private set; }
    internal int BecameKeyCount { get; private set; }
    internal int ResignKeyCount { get; private set; }
    internal int ControlActionCount { get; private set; }
    internal int KeyEventCount { get; private set; }
    internal int MouseEventCount { get; private set; }
    internal nuint LastTextureWidth { get; private set; }
    internal nuint LastTextureHeight { get; private set; }
    internal nuint LastDrawableId { get; private set; }
    internal bool LastTextureFramebufferOnly { get; private set; }
    internal int DistinctDrawableCount => _seenDrawableIds.Count;
    internal long PresentationCallbacks => Volatile.Read(ref _presentationCallbacks);
    internal long SubmittedFrames => Volatile.Read(ref _submittedFrames);
    internal long CompletedFrames => Volatile.Read(ref _completedFrames);
    internal long GpuErrors => Volatile.Read(ref _gpuErrors);
    internal int InFlightCount => Volatile.Read(ref _inFlightCount);
    internal bool IsPaused => _paused;
    internal uint Palette => _palette;
    internal double Param => _param;
    internal bool IsOpen => !_closed && !_disposed && _window.Handle != 0 && _window.IsVisible();
    internal string Name => _spec.Name;
    internal NSWindow Window => _window;
    internal NSView CanvasView => _canvasView;
    internal CAMetalLayer MetalLayer => _metalLayer;
    internal NSControl Slider => _slider;
    internal NSButton PauseButton => _pauseButton;
    internal NSButton PaletteButton => _paletteButton;
    internal double BackingScale => _backingScale;
    internal CGSize ExpectedDrawableSize => _drawableSize;
    internal Exception? HandlerException => _completedHandler.Exception ?? _presentedHandler.Exception;

    internal MetalWindow(WindowSpec spec, Renderer renderer, NSObject target, bool check)
    {
        _spec = spec;
        _param = spec.InitialParam;
        _palette = spec.InitialPalette;

        try
        {
            _completedHandler = new MTLCommandBufferHandler(OnCommandBufferCompleted);
            _presentedHandler = new MTLDrawablePresentedHandler(drawable =>
            {
                if (drawable.IsNull) throw new InvalidOperationException("Metal reported a nil drawable.");
                Interlocked.Increment(ref _presentationCallbacks);
            });

            const NSWindowStyleMask style = NSWindowStyleMaskTitled
                | NSWindowStyleMaskClosable
                | NSWindowStyleMaskMiniaturizable
                | NSWindowStyleMaskResizable;

            var allocated = NSWindow.Alloc();
            _window = allocated.InitWithContentRectStyleMaskBackingDefer(
                spec.InitialContentRect,
                style,
                NSBackingStoreType.NSBackingStoreBuffered,
                false);
            if (_window.Handle == 0)
                throw new InvalidOperationException($"Window initialization failed for {spec.Name}.");

            // Release the owned window ourselves after clearing its delegate.
            _window.SetReleasedWhenClosed(false);
            _window.SetTitle(NSString.FromString(spec.Title));
            _window.SetMinSize(new CGSize(420, 280));
            if (check)
                _window.SetAnimationBehavior(NSWindowAnimationBehavior.NSWindowAnimationBehaviorNone);

            var backdrop = NSColor.ColorWithSRGBRedGreenBlueAlpha(0.08, 0.09, 0.12, 1.0);
            _window.SetBackgroundColor(backdrop);

            var content = _window.ContentView();
            content.SetWantsLayer(true);
            unsafe { content.Layer().SetBackgroundColor((CoreGraphics.CGColorRef)backdrop.CGColor()); }

            // Create an owned CAMetalLayer and host it directly on our custom NSView subclass.
            _metalLayer = CAMetalLayer.New();
            if (_metalLayer.IsNull)
                throw new InvalidOperationException($"CAMetalLayer initialization failed for {spec.Name}.");
            _metalLayer.SetDevice(renderer.DeviceProtocol);
            _metalLayer.SetPixelFormat(Renderer.ColorFormat);
            _metalLayer.SetFramebufferOnly(true);
            _metalLayer.SetMaximumDrawableCount((nuint)MaxInFlightFrames);
            _metalLayer.SetDisplaySyncEnabled(!check);
            _metalLayer.SetAllowsNextDrawableTimeout(true);

            var initialCanvasRect = ComputeCanvasRect(content.Bounds());
            _canvasView = NativeBridge.CreateCanvasView(initialCanvasRect);
            // AppKit layer-hosting contract: assign the custom layer before enabling wantsLayer.
            _canvasView.SetLayer(_metalLayer.AsCALayer);
            _canvasView.SetWantsLayer(true);
            _canvasView.SetLayerContentsRedrawPolicy(NSViewLayerContentsRedrawPolicy.NSViewLayerContentsRedrawDuringViewResize);
            content.AddSubview(_canvasView);

            var action = NativeBridge.ControlActionSelector;
            _slider = NSSlider.SliderWithValueMinValueMaxValueTargetAction(
                _param, 0.0, 1.0, target, action).AsNSControl;
            _slider.SetContinuous(true);
            content.AddSubview(_slider.AsNSView);

            _pauseButton = NSButton.ButtonWithTitleTargetAction(NSString.FromUtf8("Pause"u8), target, action);
            content.AddSubview(_pauseButton.AsNSControl.AsNSView);

            _paletteButton = NSButton.ButtonWithTitleTargetAction(
                NSString.FromString($"Palette: {s_paletteNames[_palette]}"), target, action);
            content.AddSubview(_paletteButton.AsNSControl.AsNSView);

            var status = NSTextField.LabelWithString(NSString.FromUtf8("Starting Metal..."u8));
            status.SetTextColor(NSColor.SecondaryLabelColor());
            _statusLabel = status.AsNSControl;
            _statusLabel.SetFont(NSFont.MonospacedDigitSystemFontOfSizeWeight(11, 0.0));
            _statusLabel.SetAlignment(NSTextAlignment.NSTextAlignmentRight);
            content.AddSubview(_statusLabel.AsNSView);

            _registeredControlHandles =
            [
                _slider.Handle,
                _pauseButton.Handle,
                _paletteButton.Handle,
            ];

            ConfigureAccessibility();

            _windowDelegate = NativeBridge.CreateWindowDelegate();
            NativeBridge.RegisterWindow(this, _window.Handle, _canvasView.Handle);
            NativeBridge.RegisterControlAction(_slider.Handle, OnSliderChanged);
            NativeBridge.RegisterControlAction(_pauseButton.Handle, TogglePause);
            NativeBridge.RegisterControlAction(_paletteButton.Handle, CyclePalette);
            _window.SetDelegate(new NSWindowDelegateProtocol(_windowDelegate.Handle));

            SyncLayoutAndDrawableSize();
            _window.MakeFirstResponder(_canvasView.AsNSResponder);
            UpdateAccessibilityValue(postNotification: false);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Show(bool makeKey)
    {
        if (makeKey) _window.MakeKeyAndOrderFront(default);
        else _window.OrderFront(default);
    }

    internal void NotifyShouldClose() => ShouldCloseCount++;

    internal void NotifyWillClose()
    {
        WillCloseCount++;
        _closed = true;
    }

    internal void NotifyDidResize()
    {
        ResizeCount++;
        _resizePending = true;
        if (!_disposed && !_closed)
        {
            using var pool = new AutoreleasePool();
            SyncLayoutAndDrawableSize();
            UpdateStatusAndAccessibility(postNotification: true);
        }
    }

    internal void NotifyBackingPropertiesChanged()
    {
        BackingChangeCount++;
        _resizePending = true;
        if (!_disposed && !_closed)
        {
            using var pool = new AutoreleasePool();
            SyncLayoutAndDrawableSize();
            UpdateStatusAndAccessibility(postNotification: true);
        }
    }

    internal void NotifyKeyChanged(bool isKey)
    {
        if (isKey) BecameKeyCount++;
        else ResignKeyCount++;
    }

    internal void HandleCanvasKey(char key)
    {
        if (_closed || _disposed) return;
        KeyEventCount++;
        switch (key)
        {
            case ' ':
                TogglePause();
                break;
            case 'p':
                CyclePalette();
                break;
            case 'r':
                ResetState();
                break;
            default:
                _pulse = 1.0f;
                break;
        }
    }

    internal void HandleCanvasClick(float normalizedX, float normalizedY)
    {
        if (_closed || _disposed) return;
        MouseEventCount++;
        _focusX = normalizedX;
        _focusY = normalizedY;
        _pulse = 1.0f;
        UpdateStatusAndAccessibility(postNotification: true);
    }

    internal void SyncLayoutAndDrawableSize()
    {
        if (_closed || _disposed || _window.Handle == 0) return;

        var contentBounds = _window.ContentView().Bounds();
        var width = Math.Max(contentBounds.size.width, 200);
        var canvasRect = ComputeCanvasRect(contentBounds);
        _canvasView.SetFrame(canvasRect);

        var sliderWidth = Math.Clamp(width - 390, 90, 220);
        _slider.AsNSView.SetFrame(new CGRect(14, 16, sliderWidth, 24));
        _pauseButton.AsNSControl.AsNSView.SetFrame(new CGRect(14 + sliderWidth + 10, 12, 84, 32));
        _paletteButton.AsNSControl.AsNSView.SetFrame(new CGRect(14 + sliderWidth + 100, 12, 122, 32));
        var statusX = 14 + sliderWidth + 230;
        var statusWidth = Math.Max(80, width - statusX - 14);
        _statusLabel.AsNSView.SetFrame(new CGRect(statusX, 18, statusWidth, 18));

        var scale = _window.BackingScaleFactor();
        if (scale <= 0) scale = 1.0;
        _backingScale = scale;
        _metalLayer.AsCALayer.SetContentsScale(scale);

        var backing = _canvasView.ConvertSizeToBacking(canvasRect.size);
        var pixelWidth = Math.Max(1.0, Math.Round(backing.width));
        var pixelHeight = Math.Max(1.0, Math.Round(backing.height));
        _drawableSize = new CGSize(pixelWidth, pixelHeight);
        _metalLayer.SetDrawableSize(_drawableSize);
        _resizePending = false;
    }

    internal bool TryRenderFrame(Renderer renderer, float deltaSeconds)
    {
        if (!IsOpen) return false;
        if (_resizePending) SyncLayoutAndDrawableSize();

        // Non-blocking acquire keeps the AppKit main loop responsive when frames are in flight.
        if (!_inFlight.Wait(0))
            return false;

        Interlocked.Increment(ref _inFlightCount);
        PresentedFrameInfo? submission = null;
        try
        {
            if (!_paused)
                _phase += deltaSeconds * (float)(0.65 + _param * 1.6);
            _pulse = MathF.Max(0f, _pulse - deltaSeconds * 1.6f);

            var aspect = _drawableSize.height > 0 ? (float)(_drawableSize.width / _drawableSize.height) : 1.0f;
            var uniforms = new FrameUniforms
            {
                Time = _phase,
                Aspect = aspect,
                Param = (float)_param,
                Pulse = _pulse,
                FocusX = _focusX,
                FocusY = _focusY,
                Scene = _spec.Scene,
                Palette = _palette,
            };

            renderer.PresentFrame(_metalLayer, uniforms, _completedHandler, _presentedHandler, out submission);
            if (submission is not { } info) return false;

            LastTextureWidth = info.TextureWidth;
            LastTextureHeight = info.TextureHeight;
            LastDrawableId = info.DrawableId;
            LastTextureFramebufferOnly = info.FramebufferOnly;
            if (_seenDrawableIds.Count < MaxInFlightFrames) _seenDrawableIds.Add(info.DrawableId);

            if (SubmittedFrames % 10 == 0)
                UpdateStatusLabel();

            return true;
        }
        finally
        {
            if (submission.HasValue)
            {
                Interlocked.Increment(ref _submittedFrames);
            }
            else
            {
                Interlocked.Decrement(ref _inFlightCount);
                _inFlight.Release();
            }
        }
    }

    internal void VerifyAccessibilityState(string? expectedValueSubstring = null)
    {
        using var pool = new AutoreleasePool();
        var winA11y = _window.AsNSAccessibilityProtocol;
        if (winA11y.AccessibilityIdentifier().ToString() != $"{_spec.IdPrefix}.window")
            throw new InvalidOperationException($"{_spec.Name}: window accessibility identifier mismatch.");
        if (winA11y.AccessibilityTitle().ToString() != _spec.Title)
            throw new InvalidOperationException($"{_spec.Name}: window accessibility title mismatch.");

        var canvasA11y = _canvasView.AsNSAccessibilityProtocol;
        if (!canvasA11y.IsAccessibilityElement())
            throw new InvalidOperationException($"{_spec.Name}: canvas view is not an accessibility element.");
        if (canvasA11y.AccessibilityRole().ToString() != NSAccessibilityImageRole.ToString())
            throw new InvalidOperationException($"{_spec.Name}: canvas accessibility role mismatch.");
        if (canvasA11y.AccessibilityRoleDescription().ToString() != "Metal live viewport")
            throw new InvalidOperationException($"{_spec.Name}: canvas accessibility role description mismatch.");
        if (canvasA11y.AccessibilityIdentifier().ToString() != $"{_spec.IdPrefix}.canvas")
            throw new InvalidOperationException($"{_spec.Name}: canvas accessibility identifier mismatch.");
        if (canvasA11y.AccessibilityLabel().ToString() != _spec.CanvasLabel)
            throw new InvalidOperationException($"{_spec.Name}: canvas accessibility label mismatch.");
        if (canvasA11y.AccessibilityHelp().ToString() != _spec.CanvasHelp)
            throw new InvalidOperationException($"{_spec.Name}: canvas accessibility help mismatch.");

        var valueObj = canvasA11y.AccessibilityValue();
        var valueStr = valueObj.Handle == 0 ? "" : new NSString(valueObj.Handle).ToString();
        if (string.IsNullOrWhiteSpace(valueStr))
            throw new InvalidOperationException($"{_spec.Name}: canvas accessibility value is empty.");
        if (expectedValueSubstring != null && !valueStr.Contains(expectedValueSubstring, StringComparison.Ordinal))
            throw new InvalidOperationException($"{_spec.Name}: canvas accessibility value '{valueStr}' did not contain '{expectedValueSubstring}'.");

        var sliderA11y = _slider.AsNSView.AsNSAccessibilityProtocol;
        if (sliderA11y.AccessibilityLabel().ToString() != _spec.SliderLabel)
            throw new InvalidOperationException($"{_spec.Name}: slider accessibility label mismatch.");

        var pauseA11y = _pauseButton.AsNSControl.AsNSView.AsNSAccessibilityProtocol;
        if (pauseA11y.AccessibilityIdentifier().ToString() != $"{_spec.IdPrefix}.pause")
            throw new InvalidOperationException($"{_spec.Name}: pause button accessibility identifier mismatch.");

        var paletteA11y = _paletteButton.AsNSControl.AsNSView.AsNSAccessibilityProtocol;
        if (paletteA11y.AccessibilityIdentifier().ToString() != $"{_spec.IdPrefix}.palette")
            throw new InvalidOperationException($"{_spec.Name}: palette button accessibility identifier mismatch.");

        var statusA11y = _statusLabel.AsNSView.AsNSAccessibilityProtocol;
        if (statusA11y.AccessibilityIdentifier().ToString() != $"{_spec.IdPrefix}.status")
            throw new InvalidOperationException($"{_spec.Name}: status label accessibility identifier mismatch.");
    }

    internal void WaitForInFlightCompletion(TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        // Submission is stopped on the main thread. Acquire every permit so even the
        // final callback has released its permit before the semaphore is disposed.
        var acquired = 0;
        try
        {
            while (acquired < MaxInFlightFrames)
            {
                var remaining = timeout - watch.Elapsed;
                if (remaining <= TimeSpan.Zero || !_inFlight.Wait(remaining))
                    throw new TimeoutException($"{_spec.Name}: timed out waiting for {InFlightCount} in-flight GPU frame(s).");
                acquired++;
            }
        }
        finally
        {
            if (acquired > 0) _inFlight.Release(acquired);
        }
    }

    private void ConfigureAccessibility()
    {
        var winA11y = _window.AsNSAccessibilityProtocol;
        winA11y.SetAccessibilityIdentifier(NSString.FromString($"{_spec.IdPrefix}.window"));
        winA11y.SetAccessibilityTitle(NSString.FromString(_spec.Title));
        winA11y.SetAccessibilityHelp(NSString.FromUtf8("Independent Metal presentation window."u8));

        var canvasA11y = _canvasView.AsNSAccessibilityProtocol;
        canvasA11y.SetAccessibilityElement(true);
        canvasA11y.SetAccessibilityRole(NSAccessibilityImageRole);
        canvasA11y.SetAccessibilityRoleDescription(NSString.FromUtf8("Metal live viewport"u8));
        canvasA11y.SetAccessibilityIdentifier(NSString.FromString($"{_spec.IdPrefix}.canvas"));
        canvasA11y.SetAccessibilityLabel(NSString.FromString(_spec.CanvasLabel));
        canvasA11y.SetAccessibilityHelp(NSString.FromString(_spec.CanvasHelp));

        var sliderA11y = _slider.AsNSView.AsNSAccessibilityProtocol;
        sliderA11y.SetAccessibilityIdentifier(NSString.FromString($"{_spec.IdPrefix}.slider"));
        sliderA11y.SetAccessibilityLabel(NSString.FromString(_spec.SliderLabel));
        sliderA11y.SetAccessibilityHelp(NSString.FromUtf8("Adjusts shader wave modulation."u8));

        var pauseA11y = _pauseButton.AsNSControl.AsNSView.AsNSAccessibilityProtocol;
        pauseA11y.SetAccessibilityIdentifier(NSString.FromString($"{_spec.IdPrefix}.pause"));
        pauseA11y.SetAccessibilityLabel(NSString.FromString($"{_spec.Name} pause or resume animation"));

        var paletteA11y = _paletteButton.AsNSControl.AsNSView.AsNSAccessibilityProtocol;
        paletteA11y.SetAccessibilityIdentifier(NSString.FromString($"{_spec.IdPrefix}.palette"));
        paletteA11y.SetAccessibilityLabel(NSString.FromString($"{_spec.Name} cycle color palette"));

        var statusA11y = _statusLabel.AsNSView.AsNSAccessibilityProtocol;
        statusA11y.SetAccessibilityIdentifier(NSString.FromString($"{_spec.IdPrefix}.status"));
        statusA11y.SetAccessibilityLabel(NSString.FromString($"{_spec.Name} frame telemetry"));
    }

    private void OnSliderChanged()
    {
        if (_closed || _disposed) return;
        ControlActionCount++;
        _param = Math.Clamp(_slider.DoubleValue(), 0.0, 1.0);
        UpdateStatusAndAccessibility(postNotification: true);
    }

    private void TogglePause()
    {
        if (_closed || _disposed) return;
        ControlActionCount++;
        _paused = !_paused;
        _pauseButton.SetTitle(NSString.FromUtf8(_paused ? "Resume"u8 : "Pause"u8));
        UpdateStatusAndAccessibility(postNotification: true);
    }

    private void CyclePalette()
    {
        if (_closed || _disposed) return;
        ControlActionCount++;
        _palette = (_palette + 1u) % (uint)s_paletteNames.Length;
        _paletteButton.SetTitle(NSString.FromString($"Palette: {s_paletteNames[_palette]}"));
        UpdateStatusAndAccessibility(postNotification: true);
    }

    private void ResetState()
    {
        if (_closed || _disposed) return;
        _paused = false;
        _param = _spec.InitialParam;
        _palette = _spec.InitialPalette;
        _focusX = 0.5f;
        _focusY = 0.5f;
        _pulse = 0.7f;
        _slider.SetDoubleValue(_param);
        _pauseButton.SetTitle(NSString.FromUtf8("Pause"u8));
        _paletteButton.SetTitle(NSString.FromString($"Palette: {s_paletteNames[_palette]}"));
        UpdateStatusAndAccessibility(postNotification: true);
    }

    private void UpdateStatusAndAccessibility(bool postNotification)
    {
        UpdateStatusLabel();
        UpdateAccessibilityValue(postNotification);
    }

    private void UpdateStatusLabel()
    {
        if (_disposed || _closed) return;
        var state = _paused ? "Paused" : "Live";
        var w = (int)_drawableSize.width;
        var h = (int)_drawableSize.height;
        var gpuMs = Volatile.Read(ref _lastGpuMilliseconds);
        _statusLabel.SetStringValue(NSString.FromString($"{state} · {w}×{h} @{_backingScale:0.#}x · {CompletedFrames}f · {gpuMs:0.0}ms"));
    }

    private void UpdateAccessibilityValue(bool postNotification)
    {
        if (_disposed || _closed) return;
        var state = _paused ? "Paused" : "Running";
        var value = NSString.FromString($"{state}, {s_paletteNames[_palette]} palette, {(int)_drawableSize.width}x{(int)_drawableSize.height} px");
        _canvasView.AsNSAccessibilityProtocol.SetAccessibilityValue(value);
        if (postNotification)
            NSAccessibilityPostNotification(_canvasView, NSAccessibilityValueChangedNotification);
    }

    // Runs on a Metal completion thread. Never let exceptions unwind into native code.
    private void OnCommandBufferCompleted(MTLCommandBufferProtocol commandBuffer)
    {
        try
        {
            using var pool = new AutoreleasePool();
            if (commandBuffer.Status() != MTLCommandBufferStatus.MTLCommandBufferStatusCompleted
                || commandBuffer.Error().Handle != 0)
            {
                Interlocked.Increment(ref _gpuErrors);
            }
            var start = commandBuffer.GPUStartTime();
            var end = commandBuffer.GPUEndTime();
            if (end >= start && start > 0)
                Volatile.Write(ref _lastGpuMilliseconds, (end - start) * 1000.0);
            Interlocked.Increment(ref _completedFrames);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightCount);
            _inFlight.Release();
        }
    }

    private static CGRect ComputeCanvasRect(CGRect contentBounds) =>
        new(0, ToolbarHeight, Math.Max(1, contentBounds.size.width), Math.Max(1, contentBounds.size.height - ToolbarHeight));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (_slider.Handle != 0) _slider.SetTarget(default);
            if (_pauseButton.Handle != 0) _pauseButton.AsNSControl.SetTarget(default);
            if (_paletteButton.Handle != 0) _paletteButton.AsNSControl.SetTarget(default);

            if (_window.Handle != 0)
            {
                _window.SetDelegate(default);
                if (_window.IsVisible())
                    _window.Close();
            }
        }
        finally
        {
            NativeBridge.UnregisterWindow(_window.Handle, _canvasView.Handle, _registeredControlHandles ?? []);
            // Wait for any already-committed command buffers before releasing layer and handler.
            var drained = false;
            try
            {
                WaitForInFlightCompletion(TimeSpan.FromSeconds(5));
                drained = true;
            }
            catch (Exception ex)
            {
                NativeBridge.RecordException(ex);
            }

            _completedHandler?.Dispose();
            _presentedHandler?.Dispose();
            if (drained) _inFlight.Dispose();

            if (_canvasView.Handle != 0) objc_release(_canvasView);
            if (_metalLayer.Handle != 0) objc_release(_metalLayer);
            if (_windowDelegate.Handle != 0) objc_release(_windowDelegate);
            if (_window.Handle != 0) objc_release(_window);
        }
    }
}
