using System;
using System.Windows;
using System.Windows.Media.Imaging;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class ReceiptPreviewWindow : Window
    {
        private readonly ReceiptModel _receipt;
        private readonly BitmapSource _bitmap;

        public ReceiptPreviewWindow(ReceiptModel receipt)
        {
            InitializeComponent();
            _receipt = receipt;
            InvoiceText.Text = receipt.InvoiceNo;
            _bitmap = ReceiptRenderer.Render(receipt, ReceiptRenderer.ConfiguredDotWidth);
            ReceiptImage.Source = _bitmap;
            ReceiptImage.Width = 360;
        }

        private void Print_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var printer = SettingsRepo.PrinterName;
                if (string.IsNullOrWhiteSpace(printer)) printer = EscPosPrinter.DefaultPrinter();
                if (string.IsNullOrWhiteSpace(printer))
                {
                    Messages.Warn("لا توجد طابعة", "اختر طابعة الفواتير من صفحة الإعدادات أولاً.");
                    return;
                }

                EscPosPrinter.PrintBitmap(printer, _bitmap);
                Messages.Info("تم", "تم إرسال الفاتورة إلى الطابعة: " + printer);
            }
            catch (Exception ex)
            {
                Messages.Error("خطأ في الطباعة", "تعذرت الطباعة: " + ex.Message);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
