using MenuItem = CafeCashier.Data.MenuItem;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class TableDetailView : UserControl
    {
        public event Action BackRequested;

        private readonly string _tableId;

        /// <summary>The table this screen belongs to, for the update to come back to.</summary>
        public string TableId { get { return _tableId; } }
        private readonly DispatcherTimer _timer;
        private CafeTable _table;
        private string _activeCategory;
        private string _moveMode;

        public TableDetailView(string tableId)
        {
            InitializeComponent();
            _tableId = tableId;
            Loaded += OnLoaded;
            Unloaded += (s, e) => { if (_timer != null) _timer.Stop(); };
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => UpdateRentalTimer();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Load();
            if (!_timer.IsEnabled) _timer.Start();
        }

        public void Load()
        {
            _table = TableRepo.Get(_tableId);
            if (_table == null)
            {
                TableNameText.Text = "ترابيزة غير موجودة";
                return;
            }

            TableNameText.Text = _table.Name;
            CustomerBox.Text = _table.CustomerName ?? "";
            RentalBadge.Visibility = _table.IsRental ? Visibility.Visible : Visibility.Collapsed;
            RentalPanel.Visibility = _table.IsRental ? Visibility.Visible : Visibility.Collapsed;

            BuildCategories();
            BuildItems();
            RefreshCart();
            UpdateRentalPanel();
            UpdateRentalTimer();
        }

        // ---------------- menu ----------------

        private void BuildCategories()
        {
            CategoriesPanel.Children.Clear();
            var categories = new List<string> { "الكل" };
            categories.AddRange(ItemRepo.Categories());
            if (string.IsNullOrEmpty(_activeCategory)) _activeCategory = "الكل";

            foreach (var category in categories)
            {
                var button = new Button
                {
                    Content = category,
                    Margin = new Thickness(0, 0, 6, 6),
                    Padding = new Thickness(14, 7, 14, 7),
                    Tag = category
                };
                button.Style = (Style)FindResource(category == _activeCategory ? "PrimaryButton" : "GhostButton");
                button.Click += (s, e) =>
                {
                    _activeCategory = (string)((Button)s).Tag;
                    BuildCategories();
                    BuildItems();
                };
                CategoriesPanel.Children.Add(button);
            }
        }

        private void BuildItems()
        {
            ItemsPanel.Children.Clear();
            var items = ItemRepo.All(true);
            if (!string.IsNullOrEmpty(_activeCategory) && _activeCategory != "الكل")
                items = items.Where(i => string.Equals(i.Category, _activeCategory, StringComparison.Ordinal)).ToList();

            if (items.Count == 0)
            {
                ItemsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد أصناف في هذا القسم. أضفها من صفحة الأصناف.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    Margin = new Thickness(6, 10, 0, 0)
                });
                return;
            }

            foreach (var item in items)
            {
                var tile = new Border
                {
                    Width = 158,
                    Height = 78,
                    Margin = new Thickness(5),
                    CornerRadius = new CornerRadius(12),
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    BorderBrush = (Brush)FindResource("BorderBrush2"),
                    BorderThickness = new Thickness(1),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Padding = new Thickness(10, 8, 10, 8)
                };

                var grid = new Grid();
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var name = new TextBlock
                {
                    Text = item.Name,
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("TextBrush")
                };
                grid.Children.Add(name);

                var price = new TextBlock
                {
                    Text = Money.Format(item.Price),
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("BrassBrush")
                };
                Grid.SetRow(price, 1);
                grid.Children.Add(price);

                tile.Child = grid;
                var captured = item;
                tile.MouseLeftButtonUp += (s, e) => AddItem(captured);
                ItemsPanel.Children.Add(tile);
            }
        }

        private void AddItem(MenuItem item)
        {
            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                Messages.Warn("الوردية مغلقة", "افتح الوردية أولاً من صفحة الوردية.");
                return;
            }

            try
            {
                OrderRepo.Add(_tableId, item.Id, item.Name, item.Price, 1m, "", shift.ShiftId);
                RefreshCart();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر إضافة الصنف", ex.Message);
            }
        }

        // ---------------- cart ----------------

        private void RefreshCart()
        {
            CartPanel.Children.Clear();
            var lines = OrderRepo.ForTable(_tableId);

            foreach (var line in lines)
                CartPanel.Children.Add(BuildCartRow(line));

            if (lines.Count == 0)
            {
                CartPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد أصناف. اضغط على صنف لإضافته.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    Margin = new Thickness(2, 8, 0, 0)
                });
            }

            var ordersTotal = lines.Sum(l => l.LineTotal);
            var rental = RentalRepo.Active(_tableId);
            var rentalAmount = rental == null ? 0m : RentalMath.Quote(rental, DateTime.Now).Amount;

            CartTotalText.Text = Money.FormatWithCurrency(ordersTotal + rentalAmount);
            CartCountText.Text = ArabicWords.Lines(lines.Count);
            SettleSubtotalText.Text = Money.FormatWithCurrency(ordersTotal + rentalAmount);
            SettleTotalText.Text = Money.FormatWithCurrency(ordersTotal + rentalAmount);
        }

        private Border BuildCartRow(OrderLine line)
        {
            var row = new Border
            {
                Background = (Brush)FindResource("SurfaceAltBrush"),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var namePanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            namePanel.Children.Add(new TextBlock
            {
                Text = line.ItemName,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)FindResource("TextBrush")
            });
            namePanel.Children.Add(new TextBlock
            {
                Text = Money.Format(line.Price) + (string.IsNullOrWhiteSpace(line.Notes) ? "" : " · " + line.Notes),
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            grid.Children.Add(namePanel);

            var quantity = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
            var minus = SmallButton("-");
            minus.Click += (s, e) => { OrderRepo.SetQuantity(line.Id, line.Quantity - 1); RefreshCart(); };
            var qtyText = new TextBlock
            {
                Text = Money.Qty(line.Quantity),
                Width = 34,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold
            };
            var plus = SmallButton("+");
            plus.Click += (s, e) => { OrderRepo.SetQuantity(line.Id, line.Quantity + 1); RefreshCart(); };
            quantity.Children.Add(minus);
            quantity.Children.Add(qtyText);
            quantity.Children.Add(plus);
            Grid.SetColumn(quantity, 1);
            grid.Children.Add(quantity);

            var total = new TextBlock
            {
                Text = Money.Format(line.LineTotal),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Width = 70,
                TextAlignment = TextAlignment.Left,
                Foreground = (Brush)FindResource("BrassBrush")
            };
            Grid.SetColumn(total, 2);
            grid.Children.Add(total);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var notes = SmallButton("✎");
            notes.ToolTip = "ملاحظات";
            notes.Click += (s, e) =>
            {
                var value = PromptWindow.Ask(Window.GetWindow(this), "ملاحظات الصنف", line.Notes);
                if (value != null)
                {
                    OrderRepo.SetNotes(line.Id, value);
                    RefreshCart();
                }
            };
            var remove = SmallButton("×");
            remove.Foreground = (Brush)FindResource("DangerBrush");
            remove.Click += (s, e) => { OrderRepo.Remove(line.Id); RefreshCart(); };
            actions.Children.Add(notes);
            actions.Children.Add(remove);
            Grid.SetColumn(actions, 3);
            grid.Children.Add(actions);

            row.Child = grid;
            return row;
        }

        private Button SmallButton(string content)
        {
            var button = new Button
            {
                Content = content,
                Width = 28,
                Height = 28,
                FontSize = 14,
                Padding = new Thickness(0),
                Margin = new Thickness(2, 0, 2, 0),
                Style = (Style)FindResource("GhostButton")
            };
            return button;
        }

        // ---------------- rental ----------------

        private void UpdateRentalPanel()
        {
            var rental = RentalRepo.Active(_tableId);
            RentalStartPanel.Visibility = rental == null ? Visibility.Visible : Visibility.Collapsed;
            RentalActivePanel.Visibility = rental == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateRentalTimer()
        {
            if (_table == null || !_table.IsRental) return;
            var rental = RentalRepo.Active(_tableId);
            if (rental == null)
            {
                RentalTimerText.Text = "00:00:00";
                RentalStateText.Text = "لا يوجد إيجار نشط";
                RentalAmountText.Text = Money.FormatWithCurrency(0m);
                return;
            }

            var quote = RentalMath.Quote(rental, DateTime.Now);
            RentalTimerText.Text = Money.Time(quote.Display);
            if (quote.CountUp)
            {
                RentalStateText.Text = "مفتوح · " + quote.HalfHours + " نصف ساعة";
                RentalTimerText.Foreground = (Brush)FindResource("BrassBrush");
            }
            else if (quote.Expired)
            {
                RentalStateText.Text = "انتهى الوقت — أضف وقتاً أو أغلق الحساب";
                RentalTimerText.Foreground = (Brush)FindResource("DangerBrush");
            }
            else
            {
                RentalStateText.Text = "متبقي · " + RentalMath.TypeLabel(rental.RentalType);
                RentalTimerText.Foreground = (Brush)FindResource("BrassBrush");
            }
            RentalAmountText.Text = Money.FormatWithCurrency(quote.Amount);
        }

        private void StartRental(string type)
        {
            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                Messages.Warn("الوردية مغلقة", "افتح الوردية أولاً من صفحة الوردية.");
                return;
            }
            try
            {
                RentalRepo.Start(_tableId, type, shift.ShiftId);
                UpdateRentalPanel();
                UpdateRentalTimer();
                RefreshCart();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر بدء الإيجار", ex.Message);
            }
        }

        private void StartRental30_Click(object sender, RoutedEventArgs e) { StartRental("30min"); }
        private void StartRental60_Click(object sender, RoutedEventArgs e) { StartRental("60min"); }
        private void StartRentalOpen_Click(object sender, RoutedEventArgs e) { StartRental("open"); }

        private void AddTime30_Click(object sender, RoutedEventArgs e) { AddTime("30min"); }
        private void AddTime60_Click(object sender, RoutedEventArgs e) { AddTime("60min"); }

        private void AddTime(string type)
        {
            try
            {
                RentalRepo.AddTime(_tableId, type);
                UpdateRentalTimer();
                RefreshCart();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر إضافة الوقت", ex.Message);
            }
        }

        private void CancelRental_Click(object sender, RoutedEventArgs e)
        {
            if (!Messages.Confirm("تأكيد", "هل تريد إلغاء الإيجار؟")) return;
            RentalRepo.Cancel(_tableId);
            UpdateRentalPanel();
            UpdateRentalTimer();
            RefreshCart();
        }

        // ---------------- customer / move / merge ----------------

        private void SaveCustomer_Click(object sender, RoutedEventArgs e)
        {
            TableRepo.SetCustomer(_tableId, CustomerBox.Text);
            Messages.Notice("تم حفظ اسم العميل.");
        }

        private void Move_Click(object sender, RoutedEventArgs e) { ShowMovePanel("move"); }
        private void Merge_Click(object sender, RoutedEventArgs e) { ShowMovePanel("merge"); }

        private void ShowMovePanel(string mode)
        {
            _moveMode = mode;
            MoveTitleText.Text = mode == "move" ? "نقل الترابيزة" : "دمج الترابيزة";
            MoveHintText.Text = mode == "move"
                ? "سيتم نقل كل الأصناف والعميل إلى الترابيزة المختارة، وتبقى هذه الترابيزة فاضية."
                : "سيتم ضم أصناف هذه الترابيزة إلى الترابيزة المختارة.";

            MoveTargetsPanel.Children.Clear();
            foreach (var table in TableRepo.All())
            {
                if (table.Id == _tableId) continue;
                var button = new Button
                {
                    Content = table.Name,
                    Style = (Style)FindResource("GhostButton"),
                    Margin = new Thickness(4),
                    MinWidth = 120,
                    Tag = table.Id
                };
                button.Click += (s, e) =>
                {
                    var targetId = (string)((Button)s).Tag;
                    try
                    {
                        if (_moveMode == "move") TableRepo.MoveSession(_tableId, targetId);
                        else TableRepo.MergeSession(_tableId, targetId);
                        MovePanel.Visibility = Visibility.Collapsed;
                        if (BackRequested != null) BackRequested();
                    }
                    catch (Exception ex)
                    {
                        Messages.Error("تعذر تنفيذ العملية", ex.Message);
                    }
                };
                MoveTargetsPanel.Children.Add(button);
            }

            MovePanel.Visibility = Visibility.Visible;
        }

        private void CancelMove_Click(object sender, RoutedEventArgs e)
        {
            MovePanel.Visibility = Visibility.Collapsed;
        }

        // ---------------- settle ----------------

        private void Settle_Click(object sender, RoutedEventArgs e)
        {
            if (ShiftRepo.Active() == null)
            {
                Messages.Warn("الوردية مغلقة", "افتح الوردية أولاً من صفحة الوردية.");
                return;
            }

            var lines = OrderRepo.ForTable(_tableId);
            var rental = RentalRepo.Active(_tableId);
            if (lines.Count == 0 && rental == null)
            {
                Messages.Info("الحساب", "لا يوجد حساب على هذه الترابيزة.");
                return;
            }

            var subtotal = lines.Sum(l => l.LineTotal) + (rental == null ? 0m : RentalMath.Quote(rental, DateTime.Now).Amount);
            SettleSubtotalText.Text = Money.FormatWithCurrency(subtotal);
            SettleTotalText.Text = Money.FormatWithCurrency(subtotal);
            var discountOn = SaleTax.DiscountEnabled;
            if (DiscountRow != null) DiscountRow.Visibility = discountOn ? Visibility.Visible : Visibility.Collapsed;
            DiscountBox.Text = discountOn ? Money.Format(SaleTax.DefaultDiscount(subtotal)) : "0";
            PaymentBox.SelectedIndex = 0;
            SettlePanel.Visibility = Visibility.Visible;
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
                Messages.Warn("الوردية مغلقة", "افتح الوردية أولاً.");
                return;
            }

            var discount = SaleTax.DiscountEnabled ? Money.Parse(DiscountBox.Text) : 0m;
            var methodIndex = PaymentBox.SelectedIndex;
            var method = methodIndex == 1 ? "transfer" : "cash";

            List<SalePart> parts = null;
            if (methodIndex == 2)
            {
                var openLines = OrderRepo.ForTable(_tableId);
                var openRental = RentalRepo.Active(_tableId);
                var openSubtotal = openLines.Sum(l => l.LineTotal)
                    + (openRental == null ? 0m : RentalMath.Quote(openRental, DateTime.Now).Amount);
                var due = openSubtotal - discount + SaleTax.Amount(openSubtotal - discount, SaleTax.Rate)
                    - PaymentRepo.Total(_tableId);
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
                var receipt = parts != null
                    ? SaleRepo.SettleSplit(_tableId, parts, discount, shift, shift.CashierName)
                    : SaleRepo.Settle(_tableId, method, discount, shift, shift.CashierName);
                SettlePanel.Visibility = Visibility.Collapsed;

                var window = new ReceiptPreviewWindow(receipt);
                window.Owner = Window.GetWindow(this);
                window.ShowDialog();

                if (BackRequested != null) BackRequested();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر إتمام الحساب", ex.Message);
            }
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (BackRequested != null) BackRequested();
        }
    }
}
