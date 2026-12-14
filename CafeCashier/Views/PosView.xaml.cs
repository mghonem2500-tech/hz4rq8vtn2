using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// The till: pick an open table and work it, or sell straight over the counter with no table.
    /// One screen for both, so a cashier never has to leave it to take money.
    /// </summary>
    public partial class PosView : UserControl
    {
        private const string TableMode = "tables";
        private const string DirectMode = "direct";

        private string _mode = TableMode;
        private string _tableId;
        private decimal _shownTotal;
        private readonly List<OrderLine> _counterCart = new List<OrderLine>();
        private string _category = "";

        public PosView()
        {
            InitializeComponent();
            MoneyButton.Bind(PrepayBox, PrepayButton);
            Loaded += (s, e) => Load();
        }

        public void Load()
        {
            ApplyMode();
            BuildItems();
            RefreshTables();
            RefreshCart();
        }

        private void ApplyMode()
        {
            var tables = _mode == TableMode;
            SettleButton.IsEnabled = true;
            if (TablePickerRow != null) TablePickerRow.Visibility = tables ? Visibility.Visible : Visibility.Collapsed;
            if (CustomerBlock != null) CustomerBlock.Visibility = CustomerRepo.Enabled ? Visibility.Visible : Visibility.Collapsed;
            CartTitle.Text = tables ? "فاتورة الترابيزة" : "فاتورة بيع مباشر";
            ModeChipText.Text = tables ? "وضع الترابيزات" : "بيع مباشر";
        }

        private void BuildItems()
        {
            ItemsPanel.Children.Clear();
            var search = SearchBox.Text == null ? "" : SearchBox.Text.Trim();
            BuildCategories();
            foreach (var item in ItemRepo.All(true))
            {
                // the search always looks across the whole menu; the chips narrow it otherwise
                if (search.Length == 0 && _category.Length > 0 &&
                    !string.Equals(item.Category ?? "", _category, StringComparison.Ordinal)) continue;
                if (search.Length > 0 && item.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;

                var button = new Button
                {
                    Style = Application.Current.TryFindResource("GhostButton") as Style,
                    Width = 148,
                    Height = 64,
                    Margin = new Thickness(4),
                    Padding = new Thickness(6),
                    Tag = item.Id
                };
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock
                {
                    Text = item.Name,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    Foreground = Application.Current.TryFindResource("TextBrush") as Brush
                });
                stack.Children.Add(new TextBlock
                {
                    Text = Money.Format(item.Price),
                    FontSize = 12,
                    TextAlignment = TextAlignment.Center,
                    Foreground = Application.Current.TryFindResource("MutedBrush") as Brush
                });
                button.Content = stack;
                button.Click += Item_Click;
                ItemsPanel.Children.Add(button);
            }
        }

        private void BuildCategories()
        {
            CategoryStrip.Children.Clear();
            AddCategoryChip("الكل", "");
            foreach (var category in ItemRepo.Categories())
            {
                if (string.IsNullOrWhiteSpace(category)) continue;
                AddCategoryChip(category, category);
            }
        }

        private void AddCategoryChip(string label, string value)
        {
            var active = string.Equals(_category, value, StringComparison.Ordinal);
            var chip = new Button
            {
                Content = label,
                Style = Application.Current.TryFindResource(active ? "PrimaryButton" : "GhostButton") as Style,
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 0, 6, 0),
                Tag = value
            };
            chip.Click += Category_Click;
            CategoryStrip.Children.Add(chip);
        }

        private void Category_Click(object sender, RoutedEventArgs e)
        {
            _category = ((sender as Button).Tag as string) ?? "";
            BuildItems();
        }

        private class TablePick
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public override string ToString() { return Label; }
        }

        private void RefreshTables()
        {
            if (TablePicker == null) return;

            var open = new List<TableStatus>();
            try
            {
                foreach (var status in TableRepo.Statuses())
                {
                    if (status.IsOccupied) open.Add(status);
                }
            }
            catch (Exception ex)
            {
                TablePicker.ItemsSource = null;
                TablePicker.IsEnabled = false;
                CartSubtitle.Text = "تعذر قراءة الترابيزات: " + ex.Message;
                return;
            }

            // Sections first, then the table that has been sitting longest: the cashier reads the
            // floor the way the shop is laid out.
            open = open.OrderBy(t => string.IsNullOrEmpty(t.Table.Section) ? "zzz" : t.Table.Section)
                       .ThenByDescending(t => t.ActiveRental != null ? 0 : 1).ToList();

            var picks = new List<TablePick>();
            foreach (var status in open)
            {
                var sectionName = string.IsNullOrEmpty(status.Table.Section) ? "بدون قسم" : status.Table.Section;
                var prepaidOnTable = PaymentRepo.Total(status.Table.Id);
                var dueOnTable = status.OrdersTotal - prepaidOnTable;
                if (dueOnTable < 0m) dueOnTable = 0m;

                picks.Add(new TablePick
                {
                    Id = status.Table.Id,
                    Label = sectionName + " · " + status.Table.Name + " · " + Money.Format(dueOnTable)
                            + (prepaidOnTable > 0m ? " (مدفوع " + Money.Format(prepaidOnTable) + ")" : "")
                            + (status.OrderCount > 0 ? " · " + OrderWord(status.OrderCount) : "")
                });
            }

            TablePicker.ItemsSource = picks;
            TablePicker.IsEnabled = _mode == TableMode && picks.Count > 0;
            TablePickerRow.Visibility = _mode == TableMode ? Visibility.Visible : Visibility.Collapsed;

            TablePick chosen = null;
            foreach (var pick in picks) if (pick.Id == _tableId) chosen = pick;
            _pickingTable = true;
            TablePicker.SelectedItem = chosen;
            _pickingTable = false;

            if (_mode == TableMode && picks.Count == 0 && CartSubtitle.Text != null && !CartSubtitle.Text.StartsWith("تعذر"))
                CartSubtitle.Text = "لا توجد ترابيزة مفتوحة الآن.";
        }

        /// <summary>Arabic counts its nouns: one, two, three to ten, then the singular again.</summary>
        private static string OrderWord(int count)
        {
            return ArabicWords.Orders(count);
        }

        private void TablePicker_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_pickingTable || TablePicker == null) return;
            var pick = TablePicker.SelectedItem as TablePick;
            var id = pick != null ? pick.Id : null;
            if (!string.Equals(id, _tableId, StringComparison.Ordinal)) _tableOpenedAt = DateTime.Now;
            _tableId = id;
            _shownTotal = string.IsNullOrEmpty(id) ? 0m : OrderRepo.Total(id);
            RefreshTables();
            RefreshCart();
        }

        private void RemoveLine_Click(object sender, RoutedEventArgs e)
        {
            var lineId = (sender as Button).Tag as string;
            if (string.IsNullOrEmpty(lineId)) return;

            OrderLine target = null;
            foreach (var line in CurrentLines()) if (line.Id == lineId) { target = line; break; }
            if (target == null) return;

            var tableName = "";
            if (_mode == TableMode && !string.IsNullOrEmpty(_tableId))
            {
                var table = TableRepo.Get(_tableId);
                tableName = table != null ? table.Name : "";
            }

            var question = "هيشيل " + target.ItemName + " × " + target.Quantity.ToString(CultureInfo.InvariantCulture)
                           + " من " + (string.IsNullOrEmpty(tableName) ? "الفاتورة" : tableName) + ". الحذف نهائي.";
            if (!Messages.Confirm("حذف الصنف", question)) return;

            try
            {
                OrderRepo.Remove(lineId);
                _shownTotal = string.IsNullOrEmpty(_tableId) ? 0m : OrderRepo.Total(_tableId);
                RefreshTables();
                RefreshCart();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر حذف الصنف", ex.Message);
            }
        }

        private static string TimeOpen(TableStatus status)
        {
            if (status.ActiveRental != null)
            {
                var minutes = (int)Math.Max(0, (DateTime.Now - status.ActiveRental.StartTime).TotalMinutes);
                return "إيجار · " + ArabicWords.Minutes(minutes);
            }
            if (status.OrderCount > 0) return ArabicWords.Orders(status.OrderCount);
            return "";
        }

        private void RefreshCart()
        {
            CartList.Children.Clear();
            var lines = CurrentLines();
            var total = lines.Sum(l => l.LineTotal);

            foreach (var line in lines)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var name = new TextBlock
                {
                    Text = line.ItemName + " × " + line.Quantity.ToString(CultureInfo.InvariantCulture),
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Application.Current.TryFindResource("TextBrush") as Brush
                };
                var amount = new TextBlock
                {
                    Text = Money.Format(line.LineTotal),
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Application.Current.TryFindResource("TextBrush") as Brush
                };
                var remove = new Button
                {
                    Content = "✕",
                    Style = Application.Current.TryFindResource("GhostButton") as Style,
                    Width = 26,
                    Height = 26,
                    Padding = new Thickness(0),
                    FontSize = 11,
                    Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = "حذف الصنف",
                    Tag = line.Id
                };
                remove.Click += RemoveLine_Click;

                // name, then its price beside it, then the X at the outer edge of the row
                Grid.SetColumn(name, 0);
                Grid.SetColumn(amount, 1);
                Grid.SetColumn(remove, 2);
                row.Children.Add(name);
                row.Children.Add(amount);
                row.Children.Add(remove);
                CartList.Children.Add(row);
            }

            if (lines.Count == 0) CartList.Children.Add(Note("الفاتورة فاضية. اضغط على صنف تبدأ."));

            TotalText.Text = Money.Format(total);
            SettleTotalText.Text = Money.Format(total);

            var paid = _mode == TableMode && !string.IsNullOrEmpty(_tableId) ? PaymentRepo.Total(_tableId) : 0m;
            SettleTotalText.Text = Money.Format(total - paid);
            SettlePaidText.Text = paid > 0m
                ? "مدفوع مقدمًا " + Money.Format(paid) + " · المتبقي " + Money.Format(total - paid)
                : "";
            PrepayRow.Visibility = _mode == TableMode && !string.IsNullOrEmpty(_tableId) && total > 0m
                ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

            var tableName = "";
            if (_mode == TableMode && !string.IsNullOrEmpty(_tableId))
            {
                var table = TableRepo.Get(_tableId);
                tableName = table != null ? table.Name : "";
            }

            if (_mode == TableMode)
            {
                CartTitle.Text = string.IsNullOrEmpty(tableName) ? "فاتورة الترابيزة" : tableName;
                CartSubtitle.Text = string.IsNullOrEmpty(tableName) ? "اختار ترابيزة من القائمة" : "الطلب الحالي على " + tableName;
                ClearButton.Content = "قفل السلة";
            }
            else
            {
                CartTitle.Text = "فاتورة بيع مباشر";
                CartSubtitle.Text = "بدون ترابيزة · تتحسب بيع كاشير";
                ClearButton.Content = "إلغاء الفاتورة";
            }

            SettleTargetText.Text = string.IsNullOrEmpty(tableName) ? "بيع مباشر بدون ترابيزة" : "إغلاق " + tableName;
        }

        private DateTime _tableOpenedAt = DateTime.Now;
        private bool _pickingTable;

        private List<OrderLine> CurrentLines()
        {
            if (_mode == DirectMode) return _counterCart;
            if (string.IsNullOrEmpty(_tableId)) return new List<OrderLine>();
            try { return OrderRepo.ForTable(_tableId); }
            catch { return new List<OrderLine>(); }
        }

        private void Item_Click(object sender, RoutedEventArgs e)
        {
            if (!Session.Can(Permissions.Tables))
            {
                Messages.Warn("الصلاحيات", "لا تملك صلاحية إضافة أصناف على الترابيزات.");
                return;
            }

            var id = (sender as Button).Tag as string;
            var item = ItemRepo.All(true).FirstOrDefault(i => i.Id == id);
            if (item == null) return;

            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                Messages.Warn("الوردية مغلقة", "افتح الوردية أولاً من صفحة الوردية.");
                return;
            }

            if (_mode == TableMode)
            {
                if (string.IsNullOrEmpty(_tableId))
                {
                    Messages.Warn("لا توجد ترابيزة مختارة", "اختر ترابيزة من القائمة أولاً، أو انتقل إلى البيع المباشر.");
                    return;
                }
                var same = OrderRepo.ForTable(_tableId).FirstOrDefault(l => l.ItemId == item.Id && string.IsNullOrEmpty(l.Notes));
                if (same != null) OrderRepo.SetQuantity(same.Id, same.Quantity + 1m);
                else OrderRepo.Add(_tableId, item.Id, item.Name, item.Price, 1m, "", shift.ShiftId);
            }
            else
            {
                var existing = _counterCart.FirstOrDefault(l => l.ItemId == item.Id && string.IsNullOrEmpty(l.Notes));
                if (existing != null)
                {
                    existing.Quantity += 1m;
                }
                else
                {
                    _counterCart.Add(new OrderLine
                    {
                        ItemId = item.Id,
                        ItemName = item.Name,
                        Price = item.Price,
                        Quantity = 1m,
                        Notes = "",
                        CreatedAt = DateTime.Now
                    });
                }
            }

            RefreshTables();
            RefreshCart();
        }

        private void Table_Click(object sender, RoutedEventArgs e)
        {
            var id = (sender as Button).Tag as string;
            if (!string.Equals(id, _tableId, StringComparison.Ordinal)) _tableOpenedAt = DateTime.Now;
            _tableId = id;
            _shownTotal = string.IsNullOrEmpty(id) ? 0m : OrderRepo.Total(id);
            RefreshTables();
            RefreshCart();
        }

        /// <summary>Selects a table that already has orders, so the render shows its lines coming back.</summary>
        internal void ShowSelectedTableForRender()
        {
            _mode = TableMode;
            ApplyMode();
            var first = TableRepo.Statuses().FirstOrDefault(t => t.IsOccupied && t.OrderCount > 0);
            if (first != null)
            {
                _tableOpenedAt = DateTime.Now;
                _tableId = first.Table.Id;
                _shownTotal = OrderRepo.Total(_tableId);
            }
            RefreshTables();
            RefreshCart();
        }

        /// <summary>Puts the screen in counter mode for a screenshot.</summary>
        internal void ShowDirectForRender()
        {
            _mode = DirectMode;
            ApplyMode();
            RefreshTables();
            RefreshCart();
        }

        /// <summary>Opens the settle panel for a screenshot, with a line in the cart.</summary>
        internal void ShowSettleForRender()
        {
            _mode = DirectMode;
            ApplyMode();
            var item = ItemRepo.All(true).FirstOrDefault();
            if (item != null)
            {
                _counterCart.Add(new OrderLine
                {
                    ItemId = item.Id,
                    ItemName = item.Name,
                    Price = item.Price,
                    Quantity = 2m,
                    Notes = "",
                    CreatedAt = DateTime.Now
                });
            }
            RefreshCart();
            var renderTotal = _counterCart.Sum(l => l.LineTotal);
            SettleTotalText.Text = Money.Format(renderTotal);
            ApplyMoneyRules(renderTotal);
            SettlePanel.Visibility = Visibility.Visible;
        }

        private void ModeTables_Click(object sender, RoutedEventArgs e)
        {
            _mode = TableMode;
            ApplyMode();
            RefreshTables();
            RefreshCart();
        }

        private void ModeDirect_Click(object sender, RoutedEventArgs e)
        {
            _mode = DirectMode;
            _tableId = null;
            ApplyMode();
            RefreshTables();
            RefreshCart();
        }

        private void Search_Changed(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) BuildItems();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Load();
        }

        /// <summary>F9 from anywhere: open the settle panel for what is on the screen now.</summary>
        internal bool BeginSettle()
        {
            Settle_Click(this, new RoutedEventArgs());
            return SettlePanel != null && SettlePanel.Visibility == Visibility.Visible;
        }

        private void Settle_Click(object sender, RoutedEventArgs e)
        {
            if (!Session.Can(Permissions.Tables))
            {
                Messages.Warn("الصلاحيات", "لا تملك صلاحية تحصيل الفواتير.");
                return;
            }

            var lines = CurrentLines();
            if (lines.Count == 0)
            {
                Messages.Warn("الفاتورة فاضية", "أضف صنف واحد على الأقل قبل التحصيل.");
                return;
            }

            var linesTotal = lines.Sum(l => l.LineTotal);
            var paidNow = _mode == TableMode && !string.IsNullOrEmpty(_tableId) ? PaymentRepo.Total(_tableId) : 0m;
            SettleTotalText.Text = Money.Format(linesTotal - paidNow);
            SettlePaidText.Text = paidNow > 0m
                ? "مدفوع مقدمًا " + Money.Format(paidNow) + " · المتبقي " + Money.Format(linesTotal - paidNow)
                : "";
            if (_mode == TableMode && !string.IsNullOrEmpty(_tableId))
            {
                var table = TableRepo.Get(_tableId);
                var name = table != null ? table.Name : "الترابيزة";
                SettleTitleText.Text = "تحصيل " + name;
                SettleTargetText.Text = "هيتم إغلاق " + name + " بعد التحصيل";
            }
            else
            {
                SettleTitleText.Text = "تأكيد التحصيل";
                SettleTargetText.Text = "بيع مباشر بدون ترابيزة";
            }
            ApplyMoneyRules(linesTotal - paidNow);
            SettlePanel.Visibility = Visibility.Visible;
        }

        /// <summary>The discount box only exists when the shop takes discounts, and starts at the
        /// default percentage so a cashier does not type it every sale.</summary>
        private void ApplyMoneyRules(decimal subtotal)
        {
            var on = SaleTax.DiscountEnabled;
            if (DiscountLabel != null) DiscountLabel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (DiscountBox != null)
            {
                DiscountBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                DiscountBox.Text = on ? Money.Format(SaleTax.DefaultDiscount(subtotal)) : "0";
            }
        }

        private void Prepay_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_tableId) || _mode != TableMode) return;
            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                Messages.Warn("الوردية مغلقة", "افتح الوردية أولاً من صفحة الوردية.");
                return;
            }
            var amount = Money.Parse(PrepayBox.Text);
            if (amount <= 0m)
            {
                Messages.Warn("المبلغ", "اكتب المبلغ المدفوع مقدماً.");
                return;
            }
            var due = PaymentRepo.Due(_tableId);
            if (amount > due)
            {
                Messages.Warn("المبلغ أكبر من المتبقي", "المتبقي على الترابيزة " + Money.Format(due) + " فقط. اكتب مبلغاً في حدود المتبقي.");
                return;
            }
            try
            {
                PaymentRepo.Take(_tableId, amount, "cash", shift);
                PrepayBox.Text = "";
                RefreshCart();
                RefreshTables();
                Messages.Info("تم", "تم تسجيل دفعة مقدمة " + Money.Format(amount) + ". المتبقي على الترابيزة " + Money.Format(PaymentRepo.Due(_tableId)) + ".");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تسجيل الدفعة", ex.Message);
            }
        }

        private Customer _settleCustomer;

        private void CustomerBox_Changed(object sender, TextChangedEventArgs e)
        {
            if (CustomerHint == null) return;
            var phone = (CustomerBox.Text ?? "").Trim();
            _settleCustomer = phone.Length == 0 ? null : CustomerRepo.ByPhone(phone);
            if (phone.Length == 0) CustomerHint.Text = "";
            else if (_settleCustomer == null) CustomerHint.Text = "لا يوجد عميل بهذا الرقم، وستُحتسب الفاتورة بدون نقاط.";
            else CustomerHint.Text = _settleCustomer.Name + " · رصيده " + CustomerRepo.PointsWord(_settleCustomer.Points);
        }

        private void CancelSettle_Click(object sender, RoutedEventArgs e)
        {
            SettlePanel.Visibility = Visibility.Collapsed;
        }

                private void ConfirmSettle_Click(object sender, RoutedEventArgs e)
        {
            // A bill being settled is never interrupted by an update.
            UpdateGate.Enter();
            try { ConfirmSettleCore(sender, e); }
            finally { UpdateGate.Exit(); }
        }

        private void ConfirmSettleCore(object sender, RoutedEventArgs e)
        {
            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                Messages.Warn("الوردية مغلقة", "افتح الوردية أولاً من صفحة الوردية.");
                return;
            }

            var methodIndex = PaymentBox.SelectedIndex;
            var payment = methodIndex == 1 ? "transfer" : "cash";
            var discount = SaleTax.DiscountEnabled ? Money.Parse(DiscountBox.Text) : 0m;
            if (discount < 0m) discount = 0m;

            var lines = CurrentLines();
            var subtotal = lines.Sum(l => l.LineTotal);

            if (discount > 0m && !Session.Can(Permissions.Discount))
            {
                Messages.Warn("الصلاحيات", "لا تملك صلاحية الخصم على الفاتورة.");
                return;
            }

            if (discount > subtotal)
            {
                Messages.Warn("الخصم", "الخصم أكبر من إجمالي الفاتورة.");
                return;
            }

            List<SalePart> parts = null;
            if (methodIndex == 2)
            {
                var due = subtotal - discount + SaleTax.Amount(subtotal - discount, SaleTax.Rate);
                if (_mode == TableMode) due -= PaymentRepo.Total(_tableId);
                if (due <= 0m)
                {
                    Messages.Warn("تقسيم الدفع", "لا يوجد مبلغ متبقٍ على هذه الفاتورة.");
                    return;
                }
                parts = SplitPaymentWindow.Ask(Window.GetWindow(this), due);
                if (parts == null) return;
            }

            try
            {
                ReceiptModel receipt;
                if (_mode == TableMode)
                {
                    // another till may have changed this table while it sat selected here
                    var now = OrderRepo.Total(_tableId);
                    if (Math.Abs(now - _shownTotal) > 0.01m)
                    {
                        Messages.Warn("الترابيزة اتغيرت", "الترابيزة اتغيرت من جهاز آخر. حدّث الشاشة ثم أعد المحاولة.");
                        Load();
                        return;
                    }
                    receipt = parts != null
                        ? SaleRepo.SettleSplit(_tableId, parts, discount, shift, Session.Current != null ? Session.Current.Name : "")
                        : SaleRepo.Settle(_tableId, payment, discount, shift, Session.Current != null ? Session.Current.Name : "");
                }
                else
                {
                    receipt = parts != null
                        ? SaleRepo.SettleCounterSplit(lines, parts, discount, shift,
                            Session.Current != null ? Session.Current.Name : "", "")
                        : SaleRepo.SettleCounter(lines, payment, discount, shift,
                            Session.Current != null ? Session.Current.Name : "", "");
                    _counterCart.Clear();
                }

                if (_settleCustomer != null)
                {
                    try
                    {
                        var earned = CustomerRepo.Earn(_settleCustomer.Id, receipt.Total, receipt.InvoiceNo, "");
                        if (earned > 0m)
                            Messages.Info("نقاط العميل", "اتضاف " + CustomerRepo.PointsWord(earned) + " لـ " + _settleCustomer.Name + ".");
                    }
                    catch (Exception ex)
                    {
                        Messages.Warn("النقاط", "الفاتورة اتحفظت، بس النقاط مازادتش: " + ex.Message);
                    }
                }
                _settleCustomer = null;
                CustomerBox.Text = "";
                CustomerHint.Text = "";

                SettlePanel.Visibility = Visibility.Collapsed;
                DiscountBox.Text = "0";
                _tableId = null;
                _shownTotal = 0m;
                Load();

                Messages.Notice("تم التحصيل · " + receipt.InvoiceNo);
                try { new ReceiptPreviewWindow(receipt).Show(); } catch { }
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر التحصيل", ex.Message);
            }
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (_mode == TableMode)
            {
                // Closing the basket is not a delete. The table keeps every line it has; a line goes
                // only through its own X and a confirmation.
                _tableId = null;
                _shownTotal = 0m;
            }
            else if (_mode == DirectMode)
            {
                _counterCart.Clear();
            }
            RefreshTables();
            RefreshCart();
        }

        private TextBlock Note(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Application.Current.TryFindResource("MutedBrush") as Brush,
                Margin = new Thickness(0, 6, 0, 6)
            };
        }
    }
}
