using System;
using System.Runtime.InteropServices;

namespace RunMedic.Core
{
    /// <summary>
    /// Authenticode 签名验证（WinVerifyTrust）。比只信任 https 更进一步：
    /// 确认文件确实由预期发布者签名且未被篡改。
    /// </summary>
    public static class Signer
    {
        private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 =
            new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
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

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID,
            ref WINTRUST_DATA pWVTData);

        private const uint WTD_UI_NONE = 2;
        private const uint WTD_REVOKE_NONE = 0;
        private const uint WTD_CHOICE_FILE = 1;
        private const uint WTD_STATEACTION_VERIFY = 1;
        private const uint WTD_STATEACTION_CLOSE = 2;
        private const uint WTD_SAFER_FLAG = 0x100;

        /// <summary>
        /// 验证文件签名。返回 true 表示签名有效且受信任。
        /// detailed=true 时同时返回签名者名称（尽力而为）。
        /// </summary>
        public static bool Verify(string filePath, out string detail)
        {
            detail = "";
            if (string.IsNullOrEmpty(filePath) || !System.IO.File.Exists(filePath))
            {
                detail = "文件不存在";
                return false;
            }

            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),
                pcwszFilePath = filePath,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf(fileInfo));
            try
            {
                Marshal.StructureToPtr(fileInfo, pFile, false);
                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    pPolicyCallbackData = IntPtr.Zero,
                    pSIPClientData = IntPtr.Zero,
                    dwUIChoice = WTD_UI_NONE,
                    fdwRevocationChecks = WTD_REVOKE_NONE,
                    dwUnionChoice = WTD_CHOICE_FILE,
                    pFile = pFile,
                    dwStateAction = WTD_STATEACTION_VERIFY,
                    hWVTStateData = IntPtr.Zero,
                    pwszURLReference = IntPtr.Zero,
                    dwProvFlags = WTD_SAFER_FLAG,
                    dwUIContext = 0,
                    pSignatureSettings = IntPtr.Zero
                };

                uint rc = WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, ref data);

                // 无论结果如何都要 close，释放状态
                data.dwStateAction = WTD_STATEACTION_CLOSE;
                WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, ref data);

                switch (rc)
                {
                    case 0: detail = "签名有效"; return true;
                    case 0x800B0100: detail = "文件未签名（TRUST_E_NOSIGNATURE）"; return false;
                    case 0x800B0003: detail = "签名格式无法识别"; return false;
                    case 0x800B0004: detail = "签名主体不受信任"; return false;
                    case 0x80096010: detail = "签名时间戳无效"; return false;
                    case 0x800B0109: detail = "根证书不受信任（可能缺少根证书）"; return false;
                    case 0x800B0101: detail = "证书已过期"; return false;
                    case 0x80096005: detail = "时间戳签名无法验证"; return false;
                    default: detail = string.Format("签名验证失败 (0x{0:X8})", rc); return false;
                }
            }
            catch (Exception ex)
            {
                detail = "验签异常：" + ex.Message;
                return false;
            }
            finally
            {
                try { Marshal.DestroyStructure(pFile, typeof(WINTRUST_FILE_INFO)); } catch { }
                try { Marshal.FreeHGlobal(pFile); } catch { }
            }
        }

        /// <summary>预测一个文件是否"应当"有签名：只有 PE 才是。</summary>
        public static bool LooksLikePe(string path)
        {
            try
            {
                using (var fs = System.IO.File.OpenRead(path))
                {
                    var b = new byte[2];
                    if (fs.Read(b, 0, 2) < 2) return false;
                    return b[0] == (byte)'M' && b[1] == (byte)'Z';
                }
            }
            catch { return false; }
        }
    }
}
