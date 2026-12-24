using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using ZhengshiWMS.Core.Printing;

namespace ZhengshiWMS.Infrastructure.Printing;

public sealed record PrinterPageMetrics(double WidthMm, double HeightMm, bool Landscape, string PaperName);

public static class Win32PrinterDriver
{
    private const uint PrinterEnumLocal = 0x00000002;
    private const uint PrinterEnumConnections = 0x00000004;

    private const ushort DcPapers = 2;
    private const ushort DcPaperSize = 3;
    private const ushort DcPaperNames = 16;

    private const uint DmOutBuffer = 0x00000002;
    private const uint DmInPrompt = 0x00000004;
    private const uint DmInBuffer = 0x00000008;

    private const uint DmFieldOrientation = 0x00000001;
    private const uint DmFieldPaperSize = 0x00000002;
    private const uint DmFieldPaperLength = 0x00000004;
    private const uint DmFieldPaperWidth = 0x00000008;
    private const uint DmFieldCopies = 0x00000100;

    private const int IdOk = 1;
    private const int DevModeWMinSize = 220;

    // Win32 DEVMODEW 固定字节偏移（32/64 位完全一致）
    private const int OffsetDmFields = 72;
    private const int OffsetDmOrientation = 76;
    private const int OffsetDmPaperSize = 78;
    private const int OffsetDmPaperLength = 80;
    private const int OffsetDmPaperWidth = 82;
    private const int OffsetDmCopies = 86;
    private const int OffsetDmFormName = 102;
    private const int LengthDmFormNameBytes = 64; // 32 WCHAR

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_4W
    {
        public IntPtr pPrinterName;
        public IntPtr pServerName;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WIN_POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumPrintersW(
        uint flags, string? name, uint level, IntPtr pPrinterEnum, uint cbBuf, out uint pcbNeeded, out uint pcReturned);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDefaultPrinterW(StringBuilder? pszBuffer, ref uint pcchBuffer);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinterW(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int DocumentPropertiesW(
        IntPtr hwnd, IntPtr hPrinter, string pDeviceName, IntPtr pDevModeOutput, IntPtr pDevModeInput, uint fMode);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int DeviceCapabilitiesW(
        string pDevice, string? pPort, ushort fwCapability, IntPtr pOutput, IntPtr pDevMode);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateICW(string lpszDriver, string lpszDevice, string? lpszOutput, IntPtr lpdvmInit);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int index);

    private const int LOGPIXELSX = 88;
    private const int LOGPIXELSY = 90;
    private const int HORZSIZE = 4;
    private const int VERTSIZE = 6;
    private const int PHYSICALWIDTH = 110;
    private const int PHYSICALHEIGHT = 111;

    public static string GetDefaultPrinterName()
    {
        uint needed = 0;
        _ = GetDefaultPrinterW(null, ref needed);
        if (needed == 0 || needed > 4096)
        {
            return string.Empty;
        }
        var sb = new StringBuilder((int)needed);
        return GetDefaultPrinterW(sb, ref needed) ? sb.ToString().Trim() : string.Empty;
    }

    public static (IReadOnlyList<string> Printers, string DefaultPrinter) ListInstalledPrinters()
    {
        var defaultPrinter = GetDefaultPrinterName();
        var flags = PrinterEnumLocal | PrinterEnumConnections;

        _ = EnumPrintersW(flags, null, 4, IntPtr.Zero, 0, out var needed, out _);
        if (needed == 0)
        {
            return string.IsNullOrEmpty(defaultPrinter) ? ([], string.Empty) : ([defaultPrinter], defaultPrinter);
        }

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!EnumPrintersW(flags, null, 4, buffer, needed, out _, out var returned) || returned == 0)
            {
                return string.IsNullOrEmpty(defaultPrinter) ? ([], string.Empty) : ([defaultPrinter], defaultPrinter);
            }

            var entrySize = Marshal.SizeOf<PRINTER_INFO_4W>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var printers = new List<string>((int)returned);

            for (var i = 0; i < returned; i++)
            {
                var info = Marshal.PtrToStructure<PRINTER_INFO_4W>(IntPtr.Add(buffer, i * entrySize));
                var name = Marshal.PtrToStringUni(info.pPrinterName)?.Trim();
                if (!string.IsNullOrEmpty(name) && seen.Add(name))
                {
                    printers.Add(name);
                }
            }

            if (!string.IsNullOrEmpty(defaultPrinter) && seen.Add(defaultPrinter))
            {
                printers.Insert(0, defaultPrinter);
            }
            return (printers, defaultPrinter);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static IReadOnlyList<PrinterPaperForm> QueryPrinterPaperForms(string printerName)
    {
        var trimmed = printerName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            return [];
        }

        var count = DeviceCapabilitiesW(trimmed, null, DcPapers, IntPtr.Zero, IntPtr.Zero);
        if (count <= 0 || count > 2048)
        {
            return [];
        }

        var idsPtr = Marshal.AllocHGlobal(count * sizeof(ushort));
        var namesPtr = Marshal.AllocHGlobal(count * 64 * sizeof(char));
        var sizesPtr = Marshal.AllocHGlobal(count * Marshal.SizeOf<WIN_POINT>());

        try
        {
            var actual = DeviceCapabilitiesW(trimmed, null, DcPapers, idsPtr, IntPtr.Zero);
            if (actual <= 0)
            {
                return [];
            }
            if (actual < count)
            {
                count = actual;
            }

            var hasNames = DeviceCapabilitiesW(trimmed, null, DcPaperNames, namesPtr, IntPtr.Zero) > 0;
            var hasSizes = DeviceCapabilitiesW(trimmed, null, DcPaperSize, sizesPtr, IntPtr.Zero) > 0;

            var pointSize = Marshal.SizeOf<WIN_POINT>();
            var forms = new List<PrinterPaperForm>(count);

            for (var i = 0; i < count; i++)
            {
                var id = Marshal.ReadInt16(idsPtr, i * sizeof(short));
                var name = string.Empty;
                if (hasNames)
                {
                    var nameOffset = IntPtr.Add(namesPtr, i * 64 * sizeof(char));
                    var raw = Marshal.PtrToStringUni(nameOffset, 64) ?? string.Empty;
                    var nul = raw.IndexOf('\0');
                    name = (nul >= 0 ? raw[..nul] : raw).Trim();
                }

                double widthMm = 0;
                double heightMm = 0;
                if (hasSizes)
                {
                    var pt = Marshal.PtrToStructure<WIN_POINT>(IntPtr.Add(sizesPtr, i * pointSize));
                    widthMm = pt.X / 10.0;
                    heightMm = pt.Y / 10.0;
                }

                forms.Add(new PrinterPaperForm(id, name, widthMm, heightMm));
            }
            return forms;
        }
        finally
        {
            Marshal.FreeHGlobal(idsPtr);
            Marshal.FreeHGlobal(namesPtr);
            Marshal.FreeHGlobal(sizesPtr);
        }
    }

    public static byte[] BuildPrinterDevMode(string printerName, MatchedPaperConfig matched, byte[]? baseDevMode = null)
    {
        var trimmed = printerName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new InvalidOperationException("未选择打印机");
        }

        if (!OpenPrinterW(trimmed, out var handle, IntPtr.Zero) || handle == IntPtr.Zero)
        {
            throw new InvalidOperationException($"无法打开打印机「{trimmed}」，请确认驱动和连接状态。");
        }

        try
        {
            var size = DocumentPropertiesW(IntPtr.Zero, handle, trimmed, IntPtr.Zero, IntPtr.Zero, 0);
            if (size < DevModeWMinSize)
            {
                throw new InvalidOperationException($"无法读取打印机「{trimmed}」的驱动配置。");
            }

            var buf = new byte[size];
            if (baseDevMode is not null && baseDevMode.Length == size)
            {
                Buffer.BlockCopy(baseDevMode, 0, buf, 0, size);
            }
            else
            {
                unsafe
                {
                    fixed (byte* pBuf = buf)
                    {
                        var r1 = DocumentPropertiesW(IntPtr.Zero, handle, trimmed, (IntPtr)pBuf, IntPtr.Zero, DmOutBuffer);
                        if (r1 < 0)
                        {
                            throw new InvalidOperationException($"读取打印机「{trimmed}」默认纸张配置失败。");
                        }
                    }
                }
            }

            var dmFields = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(OffsetDmFields, 4));
            dmFields |= DmFieldOrientation | DmFieldPaperSize | DmFieldCopies;
            BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(OffsetDmCopies, 2), 1);
            BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(OffsetDmOrientation, 2), matched.Orientation);

            if (matched.PaperSizeId == DeliveryPaperPresets.WinDmPaperUser && matched.CustomWidthMm > 0 && matched.CustomHeightMm > 0)
            {
                dmFields |= DmFieldPaperWidth | DmFieldPaperLength;
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(OffsetDmPaperSize, 2), DeliveryPaperPresets.WinDmPaperUser);
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(OffsetDmPaperWidth, 2), (short)Math.Round(matched.CustomWidthMm * 10));
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(OffsetDmPaperLength, 2), (short)Math.Round(matched.CustomHeightMm * 10));
            }
            else
            {
                dmFields &= ~(DmFieldPaperWidth | DmFieldPaperLength);
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(OffsetDmPaperSize, 2), matched.PaperSizeId);
            }

            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(OffsetDmFields, 4), dmFields);

            var outBuf = new byte[size];
            unsafe
            {
                fixed (byte* pIn = buf)
                fixed (byte* pOut = outBuf)
                {
                    var r2 = DocumentPropertiesW(IntPtr.Zero, handle, trimmed, (IntPtr)pOut, (IntPtr)pIn, DmInBuffer | DmOutBuffer);
                    return r2 < 0 ? buf : outBuf;
                }
            }
        }
        finally
        {
            _ = ClosePrinter(handle);
        }
    }

    public static (byte[]? DevMode, bool Accepted) OpenPrinterPropertiesDialog(IntPtr ownerHwnd, string printerName, byte[]? currentDevMode)
    {
        var trimmed = printerName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new InvalidOperationException("未选择打印机");
        }

        if (!OpenPrinterW(trimmed, out var handle, IntPtr.Zero) || handle == IntPtr.Zero)
        {
            throw new InvalidOperationException($"无法打开打印机「{trimmed}」");
        }

        try
        {
            var size = DocumentPropertiesW(ownerHwnd, handle, trimmed, IntPtr.Zero, IntPtr.Zero, 0);
            if (size < DevModeWMinSize)
            {
                throw new InvalidOperationException($"无法打开打印机「{trimmed}」属性窗口");
            }

            var inBuf = new byte[size];
            if (currentDevMode is not null && currentDevMode.Length == size)
            {
                Buffer.BlockCopy(currentDevMode, 0, inBuf, 0, size);
            }
            else
            {
                unsafe
                {
                    fixed (byte* pIn = inBuf)
                    {
                        _ = DocumentPropertiesW(ownerHwnd, handle, trimmed, (IntPtr)pIn, IntPtr.Zero, DmOutBuffer);
                    }
                }
            }

            var outBuf = new byte[size];
            int result;
            unsafe
            {
                fixed (byte* pIn = inBuf)
                fixed (byte* pOut = outBuf)
                {
                    result = DocumentPropertiesW(ownerHwnd, handle, trimmed, (IntPtr)pOut, (IntPtr)pIn, DmInBuffer | DmInPrompt | DmOutBuffer);
                }
            }

            return result == IdOk ? (outBuf, true) : (null, false);
        }
        finally
        {
            _ = ClosePrinter(handle);
        }
    }

    public static PrinterPageMetrics? InspectPrinterPageMetrics(string printerName, byte[]? devMode)
    {
        var trimmed = printerName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        IntPtr ic;
        unsafe
        {
            fixed (byte* pDm = devMode)
            {
                var dmPtr = (devMode is not null && devMode.Length >= DevModeWMinSize) ? (IntPtr)pDm : IntPtr.Zero;
                ic = CreateICW("WINSPOOL", trimmed, null, dmPtr);
            }
        }

        if (ic == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var dpiX = GetDeviceCaps(ic, LOGPIXELSX);
            var dpiY = GetDeviceCaps(ic, LOGPIXELSY);
            var physW = GetDeviceCaps(ic, PHYSICALWIDTH);
            var physH = GetDeviceCaps(ic, PHYSICALHEIGHT);

            var widthMm = (dpiX > 0 && physW > 0) ? physW * 25.4 / dpiX : GetDeviceCaps(ic, HORZSIZE);
            var heightMm = (dpiY > 0 && physH > 0) ? physH * 25.4 / dpiY : GetDeviceCaps(ic, VERTSIZE);
            if (widthMm <= 0 || heightMm <= 0)
            {
                return null;
            }

            var paperName = string.Empty;
            if (devMode is not null && devMode.Length >= OffsetDmFormName + LengthDmFormNameBytes)
            {
                var raw = Encoding.Unicode.GetString(devMode, OffsetDmFormName, LengthDmFormNameBytes);
                var nul = raw.IndexOf('\0');
                paperName = (nul >= 0 ? raw[..nul] : raw).Trim();
            }

            return new PrinterPageMetrics(widthMm, heightMm, widthMm > heightMm, paperName);
        }
        finally
        {
            _ = DeleteDC(ic);
        }
    }
}
