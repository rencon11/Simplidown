using System.Runtime.InteropServices;
using System.Text;

namespace Simplidown.Editor;

internal static class ImeHelper
{
    public const int WM_IME_SETCONTEXT = 0x0281;
    public const int WM_IME_STARTCOMPOSITION = 0x010D;
    public const int WM_IME_ENDCOMPOSITION = 0x010E;
    public const int WM_IME_COMPOSITION = 0x010F;
    public const int WM_CHAR = 0x0102;

    public const long ISC_SHOWUICOMPOSITIONWINDOW = 0x80000000L;

    public const int GCS_COMPSTR = 0x0008;
    public const int GCS_COMPATTR = 0x0010;
    public const int GCS_CURSORPOS = 0x0080;
    public const int GCS_RESULTSTR = 0x0800;

    public const byte ATTR_INPUT = 0x00;
    public const byte ATTR_TARGET_CONVERTED = 0x01;
    public const byte ATTR_CONVERTED = 0x02;
    public const byte ATTR_TARGET_NOTCONVERTED = 0x03;
    public const byte ATTR_INPUT_ERROR = 0x04;

    private const int CFS_POINT = 0x0002;
    private const int CFS_FORCE_POSITION = 0x0020;
    private const int CFS_CANDIDATEPOS = 0x0040;
    private const int CFS_EXCLUDE = 0x0080;

    private const int NI_COMPOSITIONSTR = 0x0015;
    private const int CPS_COMPLETE = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COMPOSITIONFORM
    {
        public int dwStyle;
        public POINT ptCurrentPos;
        public RECT rcArea;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CANDIDATEFORM
    {
        public int dwIndex;
        public int dwStyle;
        public POINT ptCurrentPos;
        public RECT rcArea;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class LOGFONT
    {
        public int lfHeight;
        public int lfWidth;
        public int lfEscapement;
        public int lfOrientation;
        public int lfWeight;
        public byte lfItalic;
        public byte lfUnderline;
        public byte lfStrikeOut;
        public byte lfCharSet;
        public byte lfOutPrecision;
        public byte lfClipPrecision;
        public byte lfQuality;
        public byte lfPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string lfFaceName = string.Empty;
    }

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmGetContext(IntPtr hWnd);

    [DllImport("imm32.dll")]
    private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);

    [DllImport("imm32.dll")]
    private static extern bool ImmSetCompositionWindow(IntPtr hIMC, ref COMPOSITIONFORM lpCompForm);

    [DllImport("imm32.dll")]
    private static extern bool ImmSetCandidateWindow(IntPtr hIMC, ref CANDIDATEFORM lpCandidate);

    [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ImmSetCompositionFontW(IntPtr hIMC, LOGFONT lplf);

    [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
    private static extern int ImmGetCompositionStringW(IntPtr hIMC, int dwIndex, byte[]? lpBuf, int dwBufLen);

    [DllImport("imm32.dll")]
    private static extern bool ImmNotifyIME(IntPtr hIMC, int dwAction, int dwIndex, int dwValue);

    public static void UpdateCompositionWindow(IntPtr hWnd, Point anchorPoint, int lineHeight, Font font)
    {
        if (hWnd == IntPtr.Zero) return;
        IntPtr hIMC = ImmGetContext(hWnd);
        if (hIMC == IntPtr.Zero) return;

        try
        {
            var compForm = new COMPOSITIONFORM
            {
                dwStyle = CFS_POINT | CFS_FORCE_POSITION,
                ptCurrentPos = new POINT { x = anchorPoint.X, y = anchorPoint.Y }
            };
            ImmSetCompositionWindow(hIMC, ref compForm);

            int safeLineHeight = Math.Max(16, lineHeight);
            var candForm = new CANDIDATEFORM
            {
                dwIndex = 0,
                dwStyle = CFS_EXCLUDE,
                ptCurrentPos = new POINT { x = anchorPoint.X, y = anchorPoint.Y + safeLineHeight },
                rcArea = new RECT
                {
                    left = anchorPoint.X,
                    top = anchorPoint.Y,
                    right = anchorPoint.X + 1,
                    bottom = anchorPoint.Y + safeLineHeight
                }
            };
            if (!ImmSetCandidateWindow(hIMC, ref candForm))
            {
                candForm.dwStyle = CFS_CANDIDATEPOS;
                ImmSetCandidateWindow(hIMC, ref candForm);
            }

            var logFont = new LOGFONT();
            font.ToLogFont(logFont);
            ImmSetCompositionFontW(hIMC, logFont);
        }
        finally
        {
            ImmReleaseContext(hWnd, hIMC);
        }
    }

    public static string GetCompositionString(IntPtr hWnd, int dwIndex)
    {
        if (hWnd == IntPtr.Zero) return string.Empty;
        IntPtr hIMC = ImmGetContext(hWnd);
        if (hIMC == IntPtr.Zero) return string.Empty;

        try
        {
            int byteLen = ImmGetCompositionStringW(hIMC, dwIndex, null, 0);
            if (byteLen <= 0) return string.Empty;

            byte[] buffer = new byte[byteLen];
            int read = ImmGetCompositionStringW(hIMC, dwIndex, buffer, byteLen);
            if (read <= 0) return string.Empty;

            return Encoding.Unicode.GetString(buffer, 0, read).TrimEnd('\0');
        }
        finally
        {
            ImmReleaseContext(hWnd, hIMC);
        }
    }

    public static byte[] GetCompositionAttributes(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return [];
        IntPtr hIMC = ImmGetContext(hWnd);
        if (hIMC == IntPtr.Zero) return [];

        try
        {
            int byteLen = ImmGetCompositionStringW(hIMC, GCS_COMPATTR, null, 0);
            if (byteLen <= 0) return [];

            byte[] buffer = new byte[byteLen];
            int read = ImmGetCompositionStringW(hIMC, GCS_COMPATTR, buffer, byteLen);
            if (read <= 0) return [];

            if (read == byteLen) return buffer;
            byte[] trimmed = new byte[read];
            Array.Copy(buffer, trimmed, read);
            return trimmed;
        }
        finally
        {
            ImmReleaseContext(hWnd, hIMC);
        }
    }

    public static int GetCompositionCursorPos(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return 0;
        IntPtr hIMC = ImmGetContext(hWnd);
        if (hIMC == IntPtr.Zero) return 0;

        try
        {
            int result = ImmGetCompositionStringW(hIMC, GCS_CURSORPOS, null, 0);
            return result < 0 ? 0 : (result & 0xFFFF);
        }
        finally
        {
            ImmReleaseContext(hWnd, hIMC);
        }
    }

    public static void CompleteComposition(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return;
        IntPtr hIMC = ImmGetContext(hWnd);
        if (hIMC == IntPtr.Zero) return;

        try
        {
            ImmNotifyIME(hIMC, NI_COMPOSITIONSTR, CPS_COMPLETE, 0);
        }
        finally
        {
            ImmReleaseContext(hWnd, hIMC);
        }
    }
}
