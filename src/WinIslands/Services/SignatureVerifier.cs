using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace WinIslands.Services;

/// <summary>一个可执行文件的 Authenticode 签名状态。</summary>
public enum SignatureStatus
{
    /// <summary>无法判断（文件不存在、校验器不可用等）。</summary>
    Unknown = 0,
    /// <summary>文件没有内嵌 Authenticode 签名。</summary>
    NotSigned = 1,
    /// <summary>签名有效且证书链受信任。</summary>
    Trusted = 2,
    /// <summary>有签名，但证书链不受信任（例如自签名、根证书缺失、已过期）。</summary>
    Untrusted = 3,
    /// <summary>有签名，但文件被修改过（摘要不匹配），按篡改处理。</summary>
    Invalid = 4,
}

/// <summary>一次签名校验的完整结果。</summary>
public readonly record struct SignatureCheckResult(SignatureStatus Status, string SignerSubject, uint HResult)
{
    public bool IsTrusted => Status == SignatureStatus.Trusted;
    public bool IsTampered => Status == SignatureStatus.Invalid;
}

/// <summary>
/// Authenticode（WinVerifyTrust）封装：用于更新包的第二道身份校验。
///
/// 设计取舍：更新包的完整性已经由 GitHub 元数据里的 SHA-256 保证；
/// 这里额外验证「发布者身份」，用于区分「官方签名包」和「未签名/被别人签名的包」。
/// 因此：
///   - Trusted   → 通过
///   - NotSigned → 通过但在界面上标注「未签名」（当前发布包尚未配置证书）
///   - Untrusted → 通过但标注风险（离线机器可能缺根证书）
///   - Invalid   → 直接拒绝（签名存在但内容被改过，按篡改处理）
/// </summary>
public static class SignatureVerifier
{
    public static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 =
        new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_NONE = 0;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_VERIFY = 1;
    private const uint WTD_STATEACTION_CLOSE = 2;

    /// <summary>TRUST_E_NOSIGNATURE：文件没有内嵌签名。</summary>
    public const uint TRUST_E_NOSIGNATURE = 0x800B0100;
    /// <summary>TRUST_E_SUBJECT_FORM_UNKNOWN：签名格式不受支持。</summary>
    public const uint TRUST_E_SUBJECT_FORM_UNKNOWN = 0x800B0003;
    /// <summary>TRUST_E_PROVIDER_UNKNOWN：没有可用的签名提供程序。</summary>
    public const uint TRUST_E_PROVIDER_UNKNOWN = 0x800B0001;
    /// <summary>TRUST_E_EXPLICIT_DISTRUST：签名被显式吊销/不信任。</summary>
    public const uint TRUST_E_EXPLICIT_DISTRUST = 0x800B0111;
    /// <summary>TRUST_E_BAD_DIGEST：文件内容与签名摘要不一致（被篡改）。</summary>
    public const uint TRUST_E_BAD_DIGEST = 0x80096010;
    /// <summary>CERT_E_UNTRUSTEDROOT：证书链根不受信任。</summary>
    public const uint CERT_E_UNTRUSTEDROOT = 0x800B0109;
    /// <summary>CERT_E_EXPIRED：证书已过期。</summary>
    public const uint CERT_E_EXPIRED = 0x800B0101;
    /// <summary>CERT_E_CHAINING：证书链构建失败。</summary>
    public const uint CERT_E_CHAINING = 0x800B010A;
    /// <summary>CERT_E_REVOKED：证书已吊销。</summary>
    public const uint CERT_E_REVOKED = 0x800B010C;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string? pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

    /// <summary>
    /// 校验文件的 Authenticode 签名。任何异常都安全降级为 <see cref="SignatureStatus.Unknown"/>，绝不抛出。
    /// </summary>
    public static SignatureCheckResult Check(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new SignatureCheckResult(SignatureStatus.Unknown, string.Empty, 0);
        if (!OperatingSystem.IsWindows())
            return new SignatureCheckResult(SignatureStatus.Unknown, string.Empty, 0);

        var hresult = VerifyTrustHResult(path);
        var status = ClassifyHResult(hresult);
        var subject = status == SignatureStatus.Unknown ? string.Empty : TryGetSignerSubject(path);
        return new SignatureCheckResult(status, subject, hresult);
    }

    /// <summary>把 WinVerifyTrust 的返回码映射为三种「通过/警告/拒绝」状态。纯函数，便于测试。</summary>
    public static SignatureStatus ClassifyHResult(uint hresult)
    {
        if (hresult == 0) return SignatureStatus.Trusted;

        return hresult switch
        {
            TRUST_E_NOSIGNATURE => SignatureStatus.NotSigned,
            TRUST_E_SUBJECT_FORM_UNKNOWN => SignatureStatus.NotSigned,
            TRUST_E_PROVIDER_UNKNOWN => SignatureStatus.NotSigned,

            // 签名存在但内容与摘要不符：被改过，必须拒绝。
            TRUST_E_BAD_DIGEST => SignatureStatus.Invalid,

            // 以下都是「签名真实但证书链有问题」，允许但提示风险。
            TRUST_E_EXPLICIT_DISTRUST => SignatureStatus.Untrusted,
            CERT_E_UNTRUSTEDROOT => SignatureStatus.Untrusted,
            CERT_E_EXPIRED => SignatureStatus.Untrusted,
            CERT_E_CHAINING => SignatureStatus.Untrusted,
            CERT_E_REVOKED => SignatureStatus.Untrusted,

            _ => SignatureStatus.Unknown,
        };
    }

    private static uint VerifyTrustHResult(string path)
    {
        IntPtr fileInfoPtr = IntPtr.Zero;
        IntPtr dataPtr = IntPtr.Zero;
        try
        {
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = path,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero,
            };
            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = fileInfoPtr,
                dwStateAction = WTD_STATEACTION_VERIFY,
            };
            dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
            Marshal.StructureToPtr(data, dataPtr, false);

            var action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
            var result = WinVerifyTrust(IntPtr.Zero, action, dataPtr);

            // 释放 WinVerifyTrust 内部状态，否则会泄漏句柄。
            try
            {
                var final = Marshal.PtrToStructure<WINTRUST_DATA>(dataPtr);
                final.dwStateAction = WTD_STATEACTION_CLOSE;
                Marshal.StructureToPtr(final, dataPtr, false);
                WinVerifyTrust(IntPtr.Zero, action, dataPtr);
            }
            catch { /* ignore */ }

            return result;
        }
        catch
        {
            return 0xFFFFFFFF; // Unknown
        }
        finally
        {
            if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPtr);
        }
    }

    private static string TryGetSignerSubject(string path)
    {
        try
        {
            // CreateFromSignedFile 是唯一能直接从 PE 中取出签名证书的托管 API；
            // X509CertificateLoader 只能加载独立证书文件，不能替代这里。
#pragma warning disable SYSLIB0057
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return cert.Subject ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
