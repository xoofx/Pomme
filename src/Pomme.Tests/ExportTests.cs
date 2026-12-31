// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using static Pomme.CoreFoundation;
using static Pomme.Security;

namespace Pomme.Tests;

[TestClass]
public sealed unsafe class ExportTests
{
    [TestMethod]
    public void OpaqueDataReferencesCopyInputsAndBorrowBytesWithoutAllocating()
    {
        using var pool = new AutoreleasePool();
        Assert.AreEqual(sizeof(nint), sizeof(CFDataRef));
        Assert.IsTrue(default(CFDataRef).AsSpan().IsEmpty);
        Span<byte> source = [1, 0, 3];
        var data = CFDataRef.Create(source);
        var empty = CFDataRef.Create([]);
        try
        {
            Assert.IsFalse(data.IsNull);
            Assert.IsFalse(empty.IsNull);
            Assert.IsTrue(empty.AsSpan().IsEmpty);
            var alias = (CFDataRef)(void*)data;
            Assert.AreEqual(data, alias);
            source.Clear();
            Assert.IsTrue(alias.AsSpan().SequenceEqual((ReadOnlySpan<byte>)[1, 0, 3]));
            // Warm the same loop that we measure, including tiered JIT setup.
            _ = ReadBytes(data);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var sum = ReadBytes(data);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(30_000, sum);
            Assert.AreEqual(0L, allocated);
        }
        finally
        {
            if (!empty.IsNull) CFRelease(empty);
            if (!data.IsNull) CFRelease(data);
        }

        static int ReadBytes(CFDataRef data)
        {
            var sum = 0;
            for (var i = 0; i < 10_000; i++) sum += data.AsSpan()[2];
            return sum;
        }
    }

    [TestMethod]
    public void MacCertificateFunctionsUseTheirTwoArgumentLinkerLabels()
    {
        // Both undecorated names also resolve, but to one-argument functions. A symbol
        // lookup alone cannot verify the macOS ABI. Use a short-lived test certificate.
        using var pool = new AutoreleasePool();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Pomme tests", key, HashAlgorithmName.SHA256);
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddMinutes(-1), now.AddMinutes(5));
        var der = certificate.RawData;
        var data = CFDataRef.Create(der);
        Assert.IsFalse(data.IsNull);
        SecCertificateRef native = default;
        void* publicKey = null;
        CFDataRef serial = default;
        CFErrorRef error = default;
        try
        {
            native = SecCertificateCreateWithData(default, data);
            Assert.IsFalse(native.IsNull);
            Assert.AreEqual(0, SecCertificateCopyPublicKey(native, &publicKey));
            Assert.IsTrue(publicKey != null);
            Assert.IsGreaterThan((nuint)0, SecKeyGetBlockSize((SecKeyRef)publicKey));
            serial = SecCertificateCopySerialNumber(native, &error);
            Assert.IsTrue(!serial.IsNull && error.IsNull);
            var actual = serial.AsSpan();
            Assert.IsTrue(actual.SequenceEqual(certificate.SerialNumberBytes.Span));
        }
        finally
        {
            if (!error.IsNull) CFRelease(error);
            if (!serial.IsNull) CFRelease(serial);
            if (publicKey != null) CFRelease(publicKey);
            if (!native.IsNull) CFRelease(native);
            CFRelease(data);
        }
    }
}
