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
            _bitmap = ReceiptRenderer.Render(receipt);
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
                    MessageBox.Show("اختر طابعة الفواتير من صفحة الإعدادات أولاً.", "لا توجد طابعة",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                EscPosPrinter.PrintBitmap(printer, _bitmap);
                MessageBox.Show("تم إرسال الفاتورة إلى الطابعة: " + printer, "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذرت الطباعة: " + ex.Message, "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
