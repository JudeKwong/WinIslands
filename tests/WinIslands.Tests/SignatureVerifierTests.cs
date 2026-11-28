using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>
/// 更新包 Authenticode 校验的回归测试：
/// 只有「签名存在但摘要不符」才允许阻断更新，未签名/证书链问题只降级为提示。
/// </summary>
public sealed class SignatureVerifierTests
{
    [Fact]
    public void ClassifyHResult_TrustedOnZero()
        => Assert.Equal(SignatureStatus.Trusted, SignatureVerifier.ClassifyHResult(0));

    [Theory]
    [InlineData(SignatureVerifier.TRUST_E_NOSIGNATURE)]
    [InlineData(SignatureVerifier.TRUST_E_SUBJECT_FORM_UNKNOWN)]
    [InlineData(SignatureVerifier.TRUST_E_PROVIDER_UNKNOWN)]
    public void ClassifyHResult_NoSignatureFamily(uint hresult)
        => Assert.Equal(SignatureStatus.NotSigned, SignatureVerifier.ClassifyHResult(hresult));

    [Theory]
    [InlineData(SignatureVerifier.CERT_E_UNTRUSTEDROOT)]
    [InlineData(SignatureVerifier.CERT_E_EXPIRED)]
    [InlineData(SignatureVerifier.CERT_E_CHAINING)]
    [InlineData(SignatureVerifier.CERT_E_REVOKED)]
    [InlineData(SignatureVerifier.TRUST_E_EXPLICIT_DISTRUST)]
    public void ClassifyHResult_ChainProblemsAreUntrusted(uint hresult)
        => Assert.Equal(SignatureStatus.Untrusted, SignatureVerifier.ClassifyHResult(hresult));

    [Fact]
    public void ClassifyHResult_BadDigestIsTampered()
    {
        var status = SignatureVerifier.ClassifyHResult(SignatureVerifier.TRUST_E_BAD_DIGEST);
        Assert.Equal(SignatureStatus.Invalid, status);
        Assert.True(new SignatureCheckResult(status, "", SignatureVerifier.TRUST_E_BAD_DIGEST).IsTampered);
    }

    [Fact]
    public void ClassifyHResult_UnknownCodeStaysUnknown()
        => Assert.Equal(SignatureStatus.Unknown, SignatureVerifier.ClassifyHResult(0x80004005));

    [Fact]
    public void Check_MissingFile_ReturnsUnknown()
    {
        var result = SignatureVerifier.Check(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".exe"));
        Assert.Equal(SignatureStatus.Unknown, result.Status);
        Assert.False(result.IsTrusted);
        Assert.False(result.IsTampered);
    }

    [Fact]
    public void Check_UnsignedPayload_IsReportedAsNotSigned()
    {
        var path = Path.Combine(Path.GetTempPath(), "winislands-signature-test", Guid.NewGuid().ToString("N") + ".exe");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllBytes(path, new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 }); // 不是有效 PE，也绝不能抛异常
            var result = SignatureVerifier.Check(path);
            Assert.NotEqual(SignatureStatus.Trusted, result.Status);
            Assert.False(result.IsTampered);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    [Fact]
    public void Check_TextFile_NeverThrows()
    {
        var path = Path.Combine(Path.GetTempPath(), "winislands-signature-test", Guid.NewGuid().ToString("N") + ".txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, "not an executable");
            var result = SignatureVerifier.Check(path);
            Assert.True(result.Status is SignatureStatus.NotSigned or SignatureStatus.Unknown);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }
}
