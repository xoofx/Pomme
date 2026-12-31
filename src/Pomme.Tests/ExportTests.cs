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
        void* data;
        fixed (byte* bytes = der) data = CFDataCreate(null, bytes, der.Length);
        Assert.IsTrue(data != null);
        void* native = null;
        void* publicKey = null;
        void* serial = null;
        void* error = null;
        try
        {
            native = SecCertificateCreateWithData(null, data);
            Assert.IsTrue(native != null);
            Assert.AreEqual(0, SecCertificateCopyPublicKey(native, &publicKey));
            Assert.IsTrue(publicKey != null);
            Assert.IsGreaterThan((nuint)0, SecKeyGetBlockSize(publicKey));
            serial = SecCertificateCopySerialNumber(native, &error);
            Assert.IsTrue(serial != null && error == null);
            var actual = new ReadOnlySpan<byte>(CFDataGetBytePtr(serial), checked((int)CFDataGetLength(serial)));
            Assert.IsTrue(actual.SequenceEqual(certificate.SerialNumberBytes.Span));
        }
        finally
        {
            if (error != null) CFRelease(error);
            if (serial != null) CFRelease(serial);
            if (publicKey != null) CFRelease(publicKey);
            if (native != null) CFRelease(native);
            CFRelease(data);
        }
    }
}
