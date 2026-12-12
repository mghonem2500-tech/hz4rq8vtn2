using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// One invoice paid in more than one way. The parts must add up to the amount still due before
    /// the till will take it, so nothing is left over and nothing is counted twice.
    /// </summary>
    public partial class SplitPaymentWindow : Window
    {
        private readonly decimal _due;

        public List<SalePart> Parts { get; private set; }

        public SplitPaymentWindow(decimal due)
        {
            InitializeComponent();
            _due = due;
            Parts = new List<SalePart>();
            TotalText.Text = Money.FormatWithCurrency(due);
            Loaded += (s, e) => { CashBox.Focus(); UpdateRemain(); };
        }

        /// <summary>Asks the cashier for the parts; null when they back out.</summary>
        public static List<SalePart> Ask(Window owner, decimal due)
        {
            var window = new SplitPaymentWindow(due);
            if (owner != null && owner.IsVisible) window.Owner = owner;
            var result = window.ShowDialog();
            return result == true ? window.Parts : null;
        }

        private decimal Cash { get { return Money.Parse(CashBox.Text ?? ""); } }
        private decimal Transfer { get { return Money.Parse(TransferBox.Text ?? ""); } }

        private void UpdateRemain()
        {
            var left = _due - Cash - Transfer;
            if (left == 0m)
                RemainText.Text = "الأجزاء تساوي المطلوب. اضغط تحصيل.";
            else if (left > 0m)
                RemainText.Text = "المتبقي " + Money.FormatWithCurrency(left);
            else
                RemainText.Text = "الزيادة " + Money.FormatWithCurrency(-left) + " — الأجزاء أكبر من المطلوب.";
            if (OkButton != null) OkButton.IsEnabled = left == 0m && Cash > 0m && Transfer > 0m;
        }

        private void Part_Changed(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) UpdateRemain();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            var cash = Cash;
            var transfer = Transfer;
            if (cash <= 0m || transfer <= 0m || Math.Abs(cash + transfer - _due) > 0.001m)
            {
                Messages.Warn("تقسيم الدفع", "الأجزاء لازم تساوي المطلوب بالظبط، وكل جزء أكبر من صفر.");
                return;
            }
            Parts = new List<SalePart> { new SalePart("cash", cash), new SalePart("transfer", transfer) };
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
