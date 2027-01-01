// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using static Pomme.CoreFoundation;
using static Pomme.Foundation;
using static Pomme.Metal;
using static Pomme.Security;

namespace Pomme.Tests;

[TestClass]
public sealed unsafe class NamingTests
{
    // Selectors that differ only in their colons share a name. Every call here must bind to one
    // overload, also with default, null and plain literals. Compiling this method is the test.
    private static void OverloadsAreNeverAmbiguous(MTLRenderCommandEncoderProtocol render, MTLComputeCommandEncoderProtocol compute,
        AppKit.NSDrawer drawer, WebKit.WKWebView view, WebKit.WebView legacyView)
    {
        render.SetVertexBufferOffsetAtIndex(default, 0, 0);
        render.SetVertexBufferOffsetAtIndex(default, 0);
        render.SetVertexBufferOffsetAttributeStrideAtIndex(default, 0, 0, 0);
        render.SetVertexBufferOffsetAttributeStrideAtIndex(default, 0, 0);
        render.SetFragmentBufferOffsetAtIndex(default, 0, 0);
        render.SetFragmentBufferOffsetAtIndex(default, 0);
        render.SetObjectBufferOffsetAtIndex(default, 0, 0);
        render.SetObjectBufferOffsetAtIndex(default, 0);
        render.SetMeshBufferOffsetAtIndex(default, 0, 0);
        render.SetMeshBufferOffsetAtIndex(default, 0);
        render.SetTileBufferOffsetAtIndex(default, 0, 0);
        render.SetTileBufferOffsetAtIndex(default, 0);
        compute.SetBufferOffsetAtIndex(default, 0, 0);
        compute.SetBufferOffsetAtIndex(default, 0);
        compute.SetBufferOffsetAttributeStrideAtIndex(default, 0, 0, 0);
        compute.SetBufferOffsetAttributeStrideAtIndex(default, 0, 0);
        default(AppKit.NSWorkspace).NoteFileSystemChanged();
        default(AppKit.NSWorkspace).NoteFileSystemChanged(default);
        default(AppKit.NSFormCell).TitleWidth();
        default(AppKit.NSFormCell).TitleWidth(default);
        default(AppKit.NSSliderCell).DrawKnob();
        default(AppKit.NSSliderCell).DrawKnob(default);
        drawer.Open();
        drawer.Open(default);
        drawer.Close();
        drawer.Close(default);
        default(CoreImage.CIImage).ImageByInsertingIntermediate();
        default(CoreImage.CIImage).ImageByInsertingIntermediate(default);
        default(AudioVideoBridging.AVB17221AECPMessage).ErrorForStatusCode();
        AudioVideoBridging.AVB17221AECPMessage.ErrorForStatusCode(default);
        default(AudioVideoBridging.AVB17221ACMPMessage).ErrorForStatusCode();
        AudioVideoBridging.AVB17221ACMPMessage.ErrorForStatusCode(default);
        default(IOBluetooth.IOBluetoothDevice).OpenConnection();
        default(IOBluetooth.IOBluetoothDevice).OpenConnection(default);
        default(PDFKit.PDFPage).TransformContextForBox(default);
        default(PDFKit.PDFPage).TransformContextForBox(default, default);
        view.GoBack();
        view.GoBack(default);
        view.GoForward();
        view.GoForward(default);
        view.Reload();
        view.Reload(default);
        view.ReloadFromOrigin();
        view.ReloadFromOrigin(default);
        view.StopLoading();
        view.StopLoading(default);
        legacyView.GoBack();
        legacyView.GoBack(default);
        legacyView.GoForward();
        legacyView.GoForward(default);
        default(Matter.MTRSetupPayload).QrCodeString();
        default(Matter.MTRSetupPayload).QrCodeString(null);
    }

    [TestMethod]
    public void OverloadsSendTheirOwnSelector()
    {
        using var pool = new AutoreleasePool();
        using var device = CreateSystemDefaultDevice();
        if (device.IsNull) Assert.Inconclusive("No Metal device is available.");
        using var library = device.CreateLibrary("""
            kernel void copy(device const uint* input [[buffer(0)]], device uint* output [[buffer(1)]])
            {
                output[0] = input[0];
            }
            """u8, out _);
        using var function = library.CreateFunction("copy"u8);
        using var pipeline = device.CreateComputePipelineState(function);
        using var input = device.CreateSharedBuffer(8);
        using var output = device.CreateSharedBuffer(4);
        input.AsSpan<uint>()[0] = 11;
        input.AsSpan<uint>()[1] = 42;
        using var queue = device.CreateCommandQueue();
        using var command = queue.CreateCommandBuffer();
        using (var encoder = command.CreateComputeCommandEncoder())
        {
            encoder.SetComputePipelineState(pipeline);
            encoder.SetBuffer(output, 0, 1);
            var raw = encoder.AsProtocol;
            raw.SetBufferOffsetAtIndex(input.AsProtocol, 0, 0);
            raw.SetBufferOffsetAtIndex(4, 0); // Keeps the buffer and moves only its offset.
            encoder.DispatchThreadgroups(new(1, 1, 1), new(1, 1, 1));
        }
        command.Commit();
        command.WaitUntilCompleted();
        Assert.AreEqual(42u, output.AsSpan<uint>()[0]);
    }

    [TestMethod]
    public void BasePackageDefinesTheTypesThatFoundationNeeds()
    {
        var foundation = typeof(Foundation).Assembly;
        foreach (var type in new[] { typeof(SecTrustRef), typeof(SecIdentityRef), typeof(SSLProtocol), typeof(tls_protocol_version_t), typeof(AEDesc), typeof(FSRef) })
            Assert.AreSame(foundation, type.Assembly);
        Assert.AreNotSame(foundation, typeof(Security).Assembly);
        Assert.AreSame(typeof(Security).Assembly, typeof(CoreServices).Assembly);

        // A trust object goes from Security to Foundation without a cast.
        using var pool = new AutoreleasePool();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Pomme tests", key, HashAlgorithmName.SHA256);
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddMinutes(-1), now.AddMinutes(5));
        var data = CFDataRef.Create(certificate.RawData);
        var native = SecCertificateCreateWithData(default, data);
        var policy = SecPolicyCreateBasicX509();
        SecTrustRef trust = default;
        SecKeyRef publicKey = default;
        try
        {
            Assert.AreEqual(0, SecTrustCreateWithCertificates(native, policy, &trust));
            Assert.AreEqual((long)1, SecTrustGetCertificateCount(trust));
            Assert.IsFalse(NSURLCredential.CredentialForTrust(trust).IsNull);
            publicKey = SecCertificateCopyKey(native);
            Assert.AreEqual((nuint)32, SecKeyGetBlockSize(publicKey));
        }
        finally
        {
            if (!publicKey.IsNull) CFRelease(publicKey);
            if (!trust.IsNull) CFRelease(trust);
            if (!policy.IsNull) CFRelease(policy);
            if (!native.IsNull) CFRelease(native);
            CFRelease(data);
        }
    }

    [TestMethod]
    public void SignaturesIgnoreTheParametersOfAReturnedBlock()
    {
        // The block type in the result has two parameters of its own. Sent with them, the
        // method would take an NSError for the domain.
        using var pool = new AutoreleasePool();
        var domain = NSString.FromString("Pomme.Tests.Provider");
        Assert.AreEqual((nint)0, NSError.UserInfoValueProviderForDomain(domain));
        using var provider = new ObjCBlock(static () => { }); // Stored by Foundation, never called here.
        provider.WithHandle(block => NSError.SetUserInfoValueProviderForDomainProvider(domain, block));
        try { Assert.AreNotEqual((nint)0, NSError.UserInfoValueProviderForDomain(domain)); }
        finally { NSError.SetUserInfoValueProviderForDomainProvider(domain, 0); }
    }

    [TestMethod]
    public void ArraysOfArraysAreContiguous()
    {
        // const float srcPoints[4][2] is a pointer to eight floats.
        float* source = stackalloc float[] { 0, 0, 1, 0, 1, 1, 0, 1 };
        float* destination = stackalloc float[] { 5, 7, 6, 7, 6, 8, 5, 8 };
        Accelerate.vImage_PerpsectiveTransform transform;
        Assert.AreEqual(0L, Accelerate.vImageGetPerspectiveWarp(source, destination, &transform, 0));
        Assert.AreEqual(5f, transform.tx / transform.v, 1e-4f);
        Assert.AreEqual(7f, transform.ty / transform.v, 1e-4f);
    }

    [TestMethod]
    public void OwnersFormatWithoutCallingMetal()
    {
        Assert.AreEqual("MTLBuffer { Handle = 0x0 }", default(MTLBuffer).ToString());
        Assert.AreEqual("MTLCommandBuffer { Handle = 0x0 }", default(MTLCommandBuffer).ToString());
        Assert.AreEqual("MTLComputePipelineState { Handle = 0x0 }", default(MTLComputePipelineState).ToString());
    }

    [TestMethod]
    public void TypesHaveTheirDocumentedNames()
    {
        // Core Location re-exports these from a library that the SDK splits off.
        var position = CoreLocation.CLLocationCoordinate2DMake(48.85, 2.35);
        Assert.AreEqual(2.35, position.longitude);
        Assert.IsTrue(CoreLocation.CLLocationCoordinate2DIsValid(position));
        position.latitude = 91;
        Assert.IsFalse(CoreLocation.CLLocationCoordinate2DIsValid(position));
        Assert.IsFalse(CoreLocation.CLLocation.ClassStatic.IsNull);

        // The C headers declare struct _NSRange and struct __CGEventTapInformation.
        Assert.AreEqual(2 * sizeof(nuint), sizeof(NSRange));
        Assert.AreEqual(48, sizeof(CoreGraphics.CGEventTapInformation));
    }
}
