// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;
using Pomme;
using static Pomme.Foundation;
using static Pomme.ObjCRuntime;

namespace ExceptionProbe;

internal static unsafe class Program
{
    private const string RangeException = "NSRangeException";
    private const string StringBounds = "NSString bounds";
    private const string InvalidArgumentException = "NSInvalidArgumentException";
    private static readonly (string Name, Action Run)[] s_modes =
    [
        ("abi-returns", AbiReturns),
        ("stack-arguments", StackArguments),
        ("runtime-ownership", RuntimeOwnership),
        ("character-index", CharacterIndex),
        ("substring-range", SubstringRange),
        ("aggregate-range", AggregateRange),
        ("buffer-range", BufferRange),
        ("invalid-class-argument", InvalidClassArgument),
        ("invalid-instance-argument", InvalidInstanceArgument),
        ("missing-instance-selector", MissingInstanceSelector),
        ("missing-class-selector", MissingClassSelector),
        ("c-function", CFunction),
        ("error-out", ErrorOut),
        ("metadata-lifetime", MetadataLifetime),
        ("repeat-stress", RepeatStress),
        ("thread-isolation", ThreadIsolation),
        ("callback-nesting", CallbackNesting),
        ("callback-recorded", CallbackRecorded),
        ("callback-native-thread", CallbackNativeThread),
    ];

    private static int Main(string[] args)
    {
        // Listing never loads Foundation or calls Objective-C.
        if (args is ["--list"])
        {
            foreach (var mode in s_modes) Console.WriteLine(mode.Name);
            return 0;
        }

        if (args.Length != 1 || !s_modes.Any(mode => mode.Name == args[0]))
        {
            Console.Error.WriteLine("Usage: ExceptionProbe --list | <mode>");
            return 2;
        }

        if (!OperatingSystem.IsMacOSVersionAtLeast(26) || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            Console.Error.WriteLine("UNSUPPORTED: requires macOS 26+ and an arm64 process; no tests ran.");
            return 2;
        }

        // A dedicated thread avoids a thread-pool starvation deadlock in a callback test.
        // Each process runs just one mode; the shell also treats timeout/crash exits as failures.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(90));
            Console.Error.WriteLine($"TIMEOUT {args[0]} after 90 seconds");
            Environment.Exit(124);
        }) { IsBackground = true, Name = "ExceptionProbe watchdog" };
        watchdog.Start();

        Console.WriteLine($"BEGIN {args[0]} pid={Environment.ProcessId} {RuntimeInformation.FrameworkDescription} {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}");
        try
        {
            s_modes.Single(mode => mode.Name == args[0]).Run();
            Console.WriteLine($"PASS {args[0]}");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"FAIL {args[0]}: {exception}");
            return 1;
        }
    }

    [DllImport("libPommeFixture.dylib", EntryPoint = "fixture_create")]
    private static extern nint CreateFixture();

    [DllImport("libPommeFixture.dylib", EntryPoint = "fixture_destroy")]
    private static extern void DestroyFixture(nint fixture);

    private static void AbiReturns()
    {
        using var pool = new AutoreleasePool();
        var fixture = CreateFixture();
        try
        {
            const string name = "PommeFixtureException";
            Expect(name, "doubleValue", () => new NSNumber(fixture).DoubleValue());
            Expect(name, "floatValue", () => new NSNumber(fixture).FloatValue());
            Expect("ForeignException", "intValue", () => new NSNumber(fixture).IntValue());
            // Four doubles use the FP registers; three NSInteger fields use indirect return.
            Expect(name, "rectValue", () => new NSValue(fixture).RectValue());
            Expect(name, "operatingSystemVersion", () => new NSProcessInfo(fixture).OperatingSystemVersion());
        }
        finally
        {
            DestroyFixture(fixture);
        }

        var number = NSNumber.NumberWithDouble(-12.5);
        Check(number.DoubleValue() == -12.5 && number.FloatValue() == -12.5f, "FP argument or result changed.");
        var rect = new CoreFoundation.CGRect { origin = new() { x = 1.25, y = -2 }, size = new() { width = 3, height = 4.5 } };
        var result = NSValue.ValueWithRect(rect).RectValue();
        Check(result.origin.x == 1.25 && result.origin.y == -2 && result.size.width == 3 && result.size.height == 4.5, "HFA round trip.");
        Check(NSProcessInfo.ProcessInfo().OperatingSystemVersion().majorVersion >= 26, "Indirect result.");
        Check(default(NSProcessInfo).OperatingSystemVersion().majorVersion == 0, "Indirect result on nil must be zeroed.");
    }

    private static void StackArguments()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("ABC"u8);
        var range = new NSRange { length = 3 };
        byte* buffer = stackalloc byte[2];
        nuint used = 0;
        NSRange rest = default;
        var ok = value.GetBytesMaxLengthUsedLengthEncodingOptionsRangeRemainingRange(
            buffer, 2, &used, (nuint)NSUTF8StringEncoding, 0, range, &rest);
        Check(ok && used == 2 && buffer[0] == 'A' && buffer[1] == 'B' && rest.location == 2 && rest.length == 1,
            "Stack-passed aggregate or trailing output pointer was corrupted.");
    }

    private static void RuntimeOwnership()
    {
        using var pool = new AutoreleasePool();
        var obj = new ObjCObject(CreateFixture());
        try
        {
            const string name = "PommeFixtureException";
            Expect(name, "objc_retain", () => objc_retain(obj));
            Expect(name, "objc_autorelease", () => objc_autorelease(obj));
            Expect(name, "objc_release", () => objc_release(obj));
        }
        finally
        {
            DestroyFixture(obj.Handle);
        }
        CheckRecovery();
    }

    private static void CharacterIndex()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("range probe"u8);
        Expect(StringBounds, "characterAtIndex:", () => _ = value.CharacterAtIndex(value.Length()));
        Expect(StringBounds, "characterAtIndex:", () => _ = value.CharacterAtIndex(nuint.MaxValue));
        CheckRecovery();
    }

    private static void SubstringRange()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("range probe"u8);
        Expect(StringBounds, "substringWithRange:",
            () => _ = value.SubstringWithRange(new NSRange { location = value.Length(), length = 1 }));
        Check(value.SubstringWithRange(new NSRange { location = 6, length = 5 }).ToString() == "probe", "Object result after a range exception.");
        CheckRecovery();
    }

    private static void AggregateRange()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("range probe"u8);
        var needle = NSString.FromUtf8("probe"u8);
        // Both a by-value NSRange argument and an aggregate NSRange return.
        Expect(RangeException, "rangeOfString:options:range:",
            () => _ = value.RangeOfStringOptionsRange(needle, 0, new NSRange { location = value.Length() + 1, length = 1 }));
        var result = value.RangeOfStringOptionsRange(needle, 0, new NSRange { length = value.Length() });
        Check(result.location == 6 && result.length == 5, "Aggregate return corrupted after exception.");
        CheckRecovery();
    }

    private static void BufferRange()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("range probe"u8);
        Expect(StringBounds, "getCharacters:range:", () =>
        {
            // A real, sufficiently sized output buffer, not a null/bad pointer.
            ushort* buffer = stackalloc ushort[1];
            value.GetCharactersRange(buffer, new NSRange { location = value.Length(), length = 1 });
        });
        ushort* valid = stackalloc ushort[5];
        value.GetCharactersRange(valid, new NSRange { location = 6, length = 5 });
        Check(new string((char*)valid, 0, 5) == "probe", "Void/output-buffer call failed after exception.");
        CheckRecovery();
    }

    private static void InvalidClassArgument()
    {
        using var pool = new AutoreleasePool();
        Expect(InvalidArgumentException, "arrayWithObject:", () => _ = NSArray.ArrayWithObject(default));
        var item = NSString.FromUtf8("valid"u8);
        var array = NSArray.ArrayWithObject(item);
        Expect(RangeException, "objectAtIndex:", () => _ = array.ObjectAtIndex(1));
        Check(array.ObjectAtIndex(0).Handle == item.Handle, "Class message failed after exception.");
        CheckRecovery();
    }

    private static void InvalidInstanceArgument()
    {
        using var pool = new AutoreleasePool();
        var array = NSMutableArray.ArrayWithCapacity(1);
        Expect(InvalidArgumentException, "addObject:", () => array.AddObject(default));
        // Do not infer the failed mutation left the receiver in a usable state.
        var next = NSMutableArray.ArrayWithCapacity(1);
        var item = NSString.FromUtf8("valid"u8);
        next.AddObject(item);
        Check(next.AsNSArray.Count() == 1 && next.AsNSArray.ObjectAtIndex(0).Handle == item.Handle,
            "Fresh array did not accept a valid insertion.");
        CheckRecovery();
    }

    private static void MissingInstanceSelector()
    {
        using var pool = new AutoreleasePool();
        var instance = NSObject.New();
        try
        {
            var selector = NSSelectorFromString(NSString.FromUtf8("characterAtIndex:"u8));
            Check(!instance.AsNSObjectProtocol.RespondsToSelector(selector), "Missing-selector test requires an absent method.");
            // Deliberately use a view with an absent selector, but the correct generated call ABI.
            var exception = Expect(InvalidArgumentException, "characterAtIndex:",
                () => _ = new NSString(instance.Handle).CharacterAtIndex(0));
            Check(exception.Reason.Contains("characterAtIndex:", StringComparison.Ordinal), "Missing selector absent from reason.");
            Check(instance.AsNSObjectProtocol.RespondsToSelector(NSSelectorFromString(NSString.FromUtf8("description"u8))),
                "Receiver no longer usable after failed dispatch.");
        }
        finally
        {
            objc_release(instance);
        }
        CheckRecovery();
    }

    private static void MissingClassSelector()
    {
        using var pool = new AutoreleasePool();
        const string missing = "pommeExceptionProbeMissingClassMethod";
        var selector = NSSelectorFromString(Utf8(missing));
        var receiver = new NSObjectProtocol(NSObject.ClassStatic.Handle);
        Check(!receiver.RespondsToSelector(selector), "Class unexpectedly implements probe selector.");
        // Operation identifies the protected entry selector, not performSelector:'s nested dispatch.
        var exception = Expect(InvalidArgumentException, "performSelector:", () => _ = receiver.PerformSelector(selector));
        Check(exception.Reason.Contains(missing, StringComparison.Ordinal), "Missing class selector absent from reason.");
        CheckRecovery();
    }

    private static void CFunction()
    {
        using var pool = new AutoreleasePool();
        Expect(InvalidArgumentException, "NSGetSizeAndAlignment", InvalidTypeEncoding);
        CheckTypeEncoding();
        CheckRecovery();
    }

    private static void InvalidTypeEncoding()
    {
        // NUL-terminated storage and valid out pointers: only the type encoding is invalid.
        // '!' is not a standalone Objective-C type encoding.
        sbyte* encoding = stackalloc sbyte[2] { (sbyte)'!', 0 };
        nuint size = 0;
        nuint alignment = 0;
        _ = NSGetSizeAndAlignment(encoding, &size, &alignment);
    }

    private static void CheckTypeEncoding()
    {
        sbyte* encoding = stackalloc sbyte[2] { (sbyte)'Q', 0 };
        nuint size = 0;
        nuint alignment = 0;
        var end = NSGetSizeAndAlignment(encoding, &size, &alignment);
        Check(end == encoding + 1 && size == 8 && alignment == 8, "C return/out parameters corrupted after exception.");
    }

    private static void ErrorOut()
    {
        using var pool = new AutoreleasePool();
        // No filesystem mutation and no assumption about the user's directory contents.
        var path = Utf8($"/__pomme_exception_probe_missing_{Guid.NewGuid():N}/file");
        var first = ReadMissingFile(path);
        var domain = first.Domain().ToString();
        var code = first.Code();
        Check(domain.Length != 0 && code != 0, "NSError metadata is missing.");

        var value = NSString.FromUtf8("error out"u8);
        Expect(StringBounds, "characterAtIndex:", () => _ = value.CharacterAtIndex(value.Length()));
        var second = ReadMissingFile(path);
        Check(second.Domain().ToString() == domain && second.Code() == code, "NSError path changed after a native exception.");
        Check(first.Domain().ToString() == domain && first.Code() == code, "Previously returned NSError was corrupted.");
        CheckRecovery();
    }

    private static NSError ReadMissingFile(NSString path)
    {
        NSError error = default;
        var value = NSString.StringWithContentsOfFileEncodingError(path, (nuint)NSUTF8StringEncoding, &error);
        Check(value.Handle == 0 && error.Handle != 0, "Ordinary I/O failure must return nil and NSError, not throw.");
        return error; // Borrowed from the caller's autorelease pool.
    }

    private static void MetadataLifetime()
    {
        const string name = "PommeProbeÉ🍏Exception";
        const string reason = "Owned exception metadata: é, 🍏, 日本語\0embedded\nsecond line";
        ObjCException saved;
        string? nativeStack;
        using (var pool = new AutoreleasePool())
        {
            var native = NSException.ExceptionWithNameReasonUserInfo(Utf8(name), Utf8(reason), default);
            saved = Expect(name, "raise", native.Raise);
            Check(saved.Reason == reason, "Unicode reason did not round-trip.");
            nativeStack = saved.NativeStackTrace;
        }

        // Metadata must be managed-owned, not borrowed pointers into the now-drained pool.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        for (var i = 0; i < 32; i++)
        {
            using var pool = new AutoreleasePool();
            var native = NSException.ExceptionWithNameReasonUserInfo(Utf8($"Replacement{i}"), Utf8($"replacement {i}"), default);
            Expect($"Replacement{i}", "raise", native.Raise);
        }
        Validate(saved, name, "raise");
        Check(saved.Reason == reason && saved.NativeStackTrace == nativeStack, "Exception metadata changed after pool drain/GC/later throws.");
        using var recoveryPool = new AutoreleasePool();
        CheckRecovery();
    }

    private static void RepeatStress()
    {
        ObjCException? first = null;
        string? firstReason = null;
        for (var i = 0; i < 256; i++)
        {
            using var pool = new AutoreleasePool();
            var value = NSString.FromUtf8("Repeated exception, longer than a tagged string."u8);
            var current = Expect(StringBounds, "characterAtIndex:", () => _ = value.CharacterAtIndex(value.Length()));
            first ??= current;
            firstReason ??= current.Reason;
            Expect(InvalidArgumentException, "arrayWithObject:", () => _ = NSArray.ArrayWithObject(default));
            Expect(InvalidArgumentException, "NSGetSizeAndAlignment", InvalidTypeEncoding);
            CheckRecovery();
        }
        Validate(first!, StringBounds, "characterAtIndex:");
        Check(first!.Reason == firstReason, "Later exceptions overwrote an earlier managed exception.");
    }

    private static void ThreadIsolation()
    {
        const int count = 6;
        using var start = new ManualResetEventSlim();
        var failures = new Exception?[count];
        var threads = new Thread[count];
        for (var index = 0; index < count; index++)
        {
            var worker = index;
            threads[worker] = new Thread(() =>
            {
                try
                {
                    Check(start.Wait(TimeSpan.FromSeconds(10)), "Start barrier timed out.");
                    for (var iteration = 0; iteration < 64; iteration++)
                    {
                        using var pool = new AutoreleasePool();
                        // Keep some workers exception-free to detect another thread's stale error.
                        if ((worker & 1) == 0)
                        {
                            var name = $"PommeThread{worker}Exception";
                            var reason = $"worker={worker};iteration={iteration}";
                            var native = NSException.ExceptionWithNameReasonUserInfo(Utf8(name), Utf8(reason), default);
                            var exception = Expect(name, "raise", native.Raise);
                            Thread.Yield();
                            Check(exception.Reason == reason, "Native exception state crossed threads.");
                        }
                        CheckRecovery();
                    }
                }
                catch (Exception exception)
                {
                    failures[worker] = exception;
                }
            }) { IsBackground = true, Name = $"ExceptionProbe worker {worker}" };
            threads[worker].Start();
        }

        start.Set();
        foreach (var thread in threads)
            Check(thread.Join(TimeSpan.FromSeconds(30)), "Worker failed to finish.");
        for (var worker = 0; worker < count; worker++)
            if (failures[worker] is { } failure)
                throw new InvalidOperationException($"Worker {worker} failed.", failure);
        using var recoveryPool = new AutoreleasePool();
        CheckRecovery();
    }

    private static void CallbackNesting()
    {
        using var pool = new AutoreleasePool();
        var outerCalls = 0;
        var innerCalls = 0;
        using var outer = new ObjCBlock(() =>
        {
            using var callbackPool = new AutoreleasePool();
            outerCalls++;
            var value = NSString.FromUtf8("callback"u8);
            Expect(StringBounds, "characterAtIndex:", () => _ = value.CharacterAtIndex(value.Length()));
            using var inner = new ObjCBlock(() =>
            {
                using var innerPool = new AutoreleasePool();
                innerCalls++;
                Expect(InvalidArgumentException, "arrayWithObject:", () => _ = NSArray.ArrayWithObject(default));
                Expect(InvalidArgumentException, "NSGetSizeAndAlignment", InvalidTypeEncoding);
                CheckRecovery();
            });
            RunOperation(inner);
            Check(inner.Exception is null, $"Inner callback failed: {inner.Exception}");
            // A new exception must still target the inner call, not the surrounding Start().
            Expect(StringBounds, "substringWithRange:",
                () => _ = value.SubstringWithRange(new NSRange { location = value.Length(), length = 1 }));
            CheckRecovery();
        });

        RunOperation(outer);
        Check(outer.Exception is null, $"Outer callback failed: {outer.Exception}");
        Check(outerCalls == 1 && innerCalls == 1, "Nested callbacks did not both execute exactly once.");
        Expect(InvalidArgumentException, "arrayWithObject:", () => _ = NSArray.ArrayWithObject(default));
        CheckRecovery();
    }

    private static void CallbackRecorded()
    {
        using var pool = new AutoreleasePool();
        var calls = 0;
        using var block = new ObjCBlock(() =>
        {
            using var callbackPool = new AutoreleasePool();
            calls++;
            // No catch in the user callback. ObjCBlock must record the translated managed
            // exception, never let it unwind back through NSBlockOperation's native frames.
            _ = NSString.FromUtf8("record this exception"u8).CharacterAtIndex(nuint.MaxValue);
        });

        RunOperation(block);
        Check(block.Exception is ObjCException, "Block did not record ObjCException.");
        var first = (ObjCException)block.Exception!;
        Validate(first, StringBounds, "characterAtIndex:");
        CheckRecovery();
        RunOperation(block);
        Check(calls == 2 && ReferenceEquals(first, block.Exception), "First callback exception was lost or callback stopped executing.");
        block.Dispose();
        Validate((ObjCException)block.Exception!, StringBounds, "characterAtIndex:");
        CheckRecovery();
    }

    private static void CallbackNativeThread()
    {
        using var pool = new AutoreleasePool();
        var callerThread = Environment.CurrentManagedThreadId;
        var callbackThread = 0;
        // +new returns an owned queue. NSObjectProtocol supplies an object-returning call
        // without bypassing the generated protected dispatch.
        var queueObject = new NSObjectProtocol(NSOperationQueue.ClassStatic.Handle)
            .PerformSelector(NSSelectorFromString(NSString.FromUtf8("new"u8)));
        Check(queueObject.Handle != 0, "Could not create NSOperationQueue.");
        try
        {
            var queue = new NSOperationQueue(queueObject.Handle);
            using var block = new ObjCBlock(() =>
            {
                using var callbackPool = new AutoreleasePool();
                callbackThread = Environment.CurrentManagedThreadId;
                var value = NSString.FromUtf8("native worker"u8);
                Expect(StringBounds, "characterAtIndex:", () => _ = value.CharacterAtIndex(value.Length()));
                CheckRecovery();
            });
            var operation = CreateOperation(block);
            queue.AddOperation(operation.AsNSOperation);
            queue.WaitUntilAllOperationsAreFinished();
            Check(operation.AsNSOperation.IsFinished(), "Queued operation did not finish.");
            Check(callbackThread != 0 && callbackThread != callerThread, "Callback did not run on a native queue thread.");
            Check(block.Exception is null, $"Native-thread callback failed: {block.Exception}");
            CheckRecovery();
        }
        finally
        {
            objc_release(queueObject);
        }
    }

    private static NSBlockOperation CreateOperation(ObjCBlock block)
    {
        NSBlockOperation operation = default;
        block.WithHandle(pointer => operation = NSBlockOperation.BlockOperationWithBlock(pointer));
        Check(operation.Handle != 0, "NSBlockOperation creation returned nil.");
        return operation;
    }

    private static void RunOperation(ObjCBlock block)
    {
        var operation = CreateOperation(block);
        operation.AsNSOperation.Start();
        Check(operation.AsNSOperation.IsFinished(), "Start returned without completing the block operation.");
    }

    private static void CheckRecovery()
    {
        // Exercise successful dispatch after a failure, including runtime alloc, retain,
        // autorelease, release and nested pool push/pop. Never manufacture invalid pointers.
        ObjCObject retained;
        const string text = "Recovery string longer than a tagged pointer.";
        using (var nested = new AutoreleasePool())
            retained = objc_retain(Utf8(text));
        try
        {
            var value = new NSString(retained.Handle);
            Check(value.ToString() == text && value.CharacterAtIndex(0) == 'R', "Normal dispatch failed after exception.");
            var range = value.RangeOfString(NSString.FromUtf8("string"u8));
            Check(range.location == 9 && range.length == 6, "Normal aggregate dispatch failed after exception.");
            Check(default(NSString).CharacterAtIndex(0) == 0, "Nil scalar receiver no longer returns zero.");
            var nilRange = default(NSString).RangeOfString(value);
            Check(nilRange.location == 0 && nilRange.length == 0, "Nil aggregate receiver no longer returns zero.");
            Check(objc_retain(default).Handle == 0, "Retaining nil no longer returns nil.");
            objc_release(default);
            CheckTypeEncoding();
            var instance = NSObject.Alloc().Init();
            Check(instance.Handle != 0, "Allocation/init failed after exception.");
            objc_release(instance);
        }
        finally
        {
            objc_release(retained);
        }
    }

    private static NSString Utf8(string value) => NSString.FromUtf8(Encoding.UTF8.GetBytes(value));

    private static ObjCException Expect(string name, string operation, Action action)
    {
        try
        {
            action();
        }
        catch (ObjCException exception)
        {
            Validate(exception, name, operation);
            return exception;
        }
        throw new InvalidOperationException($"Expected {name} from {operation}, but the native call returned.");
    }

    private static void Validate(ObjCException exception, string name, string operation)
    {
        // Different NSString implementations report either name. Direct Clang
        // controls on macOS 27 return NSInvalidArgumentException for these accessors.
        var matches = name == StringBounds ? exception.Name is RangeException or InvalidArgumentException : exception.Name == name;
        Check(matches, $"Expected {name}, got {exception.Name} ({exception.Reason}).");
        Check(exception.Operation == operation, $"Expected operation {operation}, got {exception.Operation}.");
        Check(!string.IsNullOrWhiteSpace(exception.Reason), "Native reason was not captured.");
        Check(!string.IsNullOrWhiteSpace(exception.Message), "Managed exception message is empty.");
        Check(exception.NativeStackTrace is null || !string.IsNullOrWhiteSpace(exception.NativeStackTrace),
            "Native stack must be null when unavailable, otherwise nonempty.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
