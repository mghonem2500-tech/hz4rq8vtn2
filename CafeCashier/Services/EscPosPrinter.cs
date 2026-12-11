using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;

namespace CafeCashier.Services
{
    /// <summary>
    /// Sends ESC/POS raster data to a Windows printer queue as a RAW job.
    /// Receipts are sent as graphics, so Arabic prints correctly on any thermal printer
    /// without relying on the printer's code pages.
    /// </summary>
    public static class EscPosPrinter
    {
        public static List<string> InstalledPrinters()
        {
            var list = new List<string>();
            try
            {
                foreach (string name in PrinterSettings.InstalledPrinters) list.Add(name);
            }
            catch { }
            return list;
        }

        public static string DefaultPrinter()
        {
            try { return new PrinterSettings().PrinterName; }
            catch { return ""; }
        }

        public static void PrintBitmap(string printerName, BitmapSource image, bool cutPaper = true)
        {
            var payload = BuildRasterPayload(image, cutPaper);
            if (string.IsNullOrWhiteSpace(printerName)) throw new InvalidOperationException("لم يتم اختيار الطابعة من الإعدادات");
            SendBytes(printerName, payload);
        }

        public static byte[] BuildRasterPayload(BitmapSource image, bool cutPaper)
        {
            int width = image.PixelWidth;
            int height = image.PixelHeight;

            var converted = new FormatConvertedBitmap();
            converted.BeginInit();
            converted.Source = image;
            converted.DestinationFormat = System.Windows.Media.PixelFormats.Bgra32;
            converted.EndInit();

            int stride = width * 4;
            var pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);

            var output = new List<byte>(capacity: 4096);
            output.AddRange(new byte[] { 0x1B, 0x40 });          // ESC @ init
            output.AddRange(new byte[] { 0x1B, 0x61, 0x00 });    // left align

            int bytesPerRow = (width + 7) / 8;
            for (int y = 0; y < height; y += 24)
            {
                int bandRows = Math.Min(24, height - y);
                output.AddRange(new byte[] { 0x1B, 0x33, 0x00 });                 // line spacing 0
                output.AddRange(new byte[] { 0x1D, 0x76, 0x30, 0x00,
                    (byte)(bytesPerRow & 0xFF), (byte)((bytesPerRow >> 8) & 0xFF),
                    (byte)(bandRows & 0xFF), (byte)((bandRows >> 8) & 0xFF) });   // GS v 0 raster

                for (int row = 0; row < bandRows; row++)
                {
                    int pixelRow = y + row;
                    for (int bx = 0; bx < bytesPerRow; bx++)
                    {
                        byte b = 0;
                        for (int bit = 0; bit < 8; bit++)
                        {
                            int x = bx * 8 + bit;
                            if (x >= width) continue;
                            int idx = pixelRow * stride + x * 4;
                            int alpha = pixels[idx + 3];
                            int lum = (pixels[idx + 2] * 299 + pixels[idx + 1] * 587 + pixels[idx] * 114) / 1000;
                            if (alpha > 100 && lum < 128) b |= (byte)(0x80 >> bit);
                        }
                        output.Add(b);
                    }
                }
                output.AddRange(new byte[] { 0x1B, 0x32 });                       // restore spacing
            }

            output.AddRange(new byte[] { 0x1B, 0x64, 0x03 });                     // feed 3 lines
            if (cutPaper) output.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 }); // partial cut
            return output.ToArray();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private class DOCINFOW
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string pDocName;
            [MarshalAs(UnmanagedType.LPWStr)] public string pOutputFile;
            [MarshalAs(UnmanagedType.LPWStr)] public string pDataType;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenPrinterW")]
        private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool ClosePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "StartDocPrinterW")]
        private static extern bool StartDocPrinter(IntPtr hPrinter, int level, [In, MarshalAs(UnmanagedType.LPStruct)] DOCINFOW di);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndDocPrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool StartPagePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndPagePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);

        public static void SendBytes(string printerName, byte[] bytes)
        {
            IntPtr hPrinter;
            if (!OpenPrinter(printerName, out hPrinter, IntPtr.Zero))
                throw new InvalidOperationException("تعذر فتح الطابعة: " + printerName);

            try
            {
                var doc = new DOCINFOW { pDocName = "CafeCashier Receipt", pDataType = "RAW", pOutputFile = null };
                if (!StartDocPrinter(hPrinter, 1, doc))
                    throw new InvalidOperationException("تعذر بدء مهمة الطباعة");
                try
                {
                    if (!StartPagePrinter(hPrinter))
                        throw new InvalidOperationException("تعذر بدء الصفحة");
                    try
                    {
                        IntPtr unmanaged = Marshal.AllocHGlobal(bytes.Length);
                        try
                        {
                            Marshal.Copy(bytes, 0, unmanaged, bytes.Length);
                            int written;
                            if (!WritePrinter(hPrinter, unmanaged, bytes.Length, out written))
                                throw new InvalidOperationException("تعذر إرسال البيانات للطابعة");
                        }
                        finally { Marshal.FreeHGlobal(unmanaged); }
                    }
                    finally { EndPagePrinter(hPrinter); }
                }
                finally { EndDocPrinter(hPrinter); }
            }
            finally { ClosePrinter(hPrinter); }
        }
    }
}
