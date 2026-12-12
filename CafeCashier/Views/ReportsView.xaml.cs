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
    /// The reports page: one filter bar and one tab per report, in the order he asked for. Every
    /// figure comes from the same tables the screens write, so any number here can be opened and
    /// checked on its own page. A period with nothing in it says so instead of drawing an empty table.
    /// </summary>
    public partial class ReportsView : UserControl
    {
        private static readonly string[] TabNames = new string[]
        {
            "المبيعات", "المنتجات", "المرتجعات", "العملاء", "المصروفات", "الرواتب",
            "المخزون الحالي", "الإيراد اليومي", "الإدارة المالية", "استهلاك الموظفين", "استهلاك المواد", "الورديات"
        };

        private readonly List<StackPanel> _panels = new List<StackPanel>();
        private bool _building;

        public ReportsView()
        {
            InitializeComponent();
            BuildTabs();
            Loaded += (s, e) => Load();
        }

        private void BuildTabs()
        {
            var today = BusinessDate.Today(DateTime.Now);
            FromBox.Text = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
            ToBox.Text = today.ToString("yyyy-MM-dd");

            _building = true;
            ReportTabs.Items.Clear();
            _panels.Clear();
            for (var i = 0; i < TabNames.Length; i++)
            {
                // the shifts report inside the reports page is for whoever may see shift reports
                if (i == TabNames.Length - 1 && !Session.Can(Permissions.Reports)) continue;

                var panel = new StackPanel();
                _panels.Add(panel);
                var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                scroll.Content = panel;
                ReportTabs.Items.Add(new TabItem { Header = TabNames[i], Content = scroll });
            }
            _building = false;
            if (ReportTabs.Items.Count > 0) ReportTabs.SelectedIndex = 0;
        }

        public void Load()
        {
            if (FromBox == null || ToBox == null) return;
            if (string.IsNullOrWhiteSpace(FromBox.Text)) FromBox.Text = BusinessDate.Key();
            if (string.IsNullOrWhiteSpace(ToBox.Text)) ToBox.Text = BusinessDate.Key();
            BuildTab(ReportTabs.SelectedIndex);
        }

        private string From { get { return (FromBox.Text ?? "").Trim(); } }
        private string To { get { return (ToBox.Text ?? "").Trim(); } }
        private string Search { get { return (SearchBox.Text ?? "").Trim(); } }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private Style Style(string key)
        {
            return (Style)Application.Current.TryFindResource(key);
        }

        private void BuildTab(int index)
        {
            if (index < 0 || index >= _panels.Count) return;
            var panel = _panels[index];
            panel.Children.Clear();
            PeriodText.Text = "من " + From + " إلى " + To;

            switch (TabNames[index])
            {
                case "المبيعات": BuildSales(panel); break;
                case "المنتجات": BuildProducts(panel); break;
                case "المرتجعات": BuildReturns(panel); break;
                case "العملاء": BuildCustomers(panel); break;
                case "المصروفات": BuildExpenses(panel); break;
                case "الرواتب": BuildPayroll(panel); break;
                case "المخزون الحالي": BuildStock(panel); break;
                case "الإيراد اليومي": BuildDaily(panel); break;
                case "الإدارة المالية": BuildFinance(panel); break;
                case "استهلاك الموظفين": BuildConsumptionByUser(panel); break;
                case "استهلاك المواد": BuildConsumptionByMaterial(panel); break;
                case "الورديات": BuildShifts(panel); break;
            }
        }

        private void Figures(StackPanel panel, string[][] pairs)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            for (var i = 0; i < pairs.Length; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (var i = 0; i < pairs.Length; i++)
            {
                var card = new Border { Style = Style("Card"), Padding = new Thickness(14), Margin = new Thickness(i == pairs.Length - 1 ? 0 : 5, 0, i == 0 ? 0 : 5, 0) };
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock { Text = pairs[i][0], Style = Style("Muted"), FontSize = 11 });
                stack.Children.Add(new TextBlock
                {
                    Text = pairs[i][1],
                    Style = Style("Money"),
                    FontSize = 15,
                    Margin = new Thickness(0, 4, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                card.Child = stack;
                Grid.SetColumn(card, i);
                grid.Children.Add(card);
            }
            panel.Children.Add(grid);
        }

        private void Table(StackPanel panel, string title, string[] headers, List<string[]> rows, double[] widths, string empty)
        {
            var card = new Border { Style = Style("Card"), Padding = new Thickness(16), VerticalAlignment = VerticalAlignment.Top };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = rows.Count == 0 ? title : title + " · " + rows.Count.ToString(CultureInfo.InvariantCulture),
                Style = Style("H2"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            if (rows.Count == 0)
            {
                stack.Children.Add(new TextBlock { Text = empty, FontSize = 12, Foreground = Brush("MutedBrush"), TextWrapping = TextWrapping.Wrap });
                card.Child = stack;
                panel.Children.Add(card);
                return;
            }

            stack.Children.Add(Row(headers, widths, true));
            foreach (var row in rows) stack.Children.Add(Row(row, widths, false));
            card.Child = stack;
            panel.Children.Add(card);
            ListRows.Shade(stack);
        }

        private Grid Row(string[] cells, double[] widths, bool header)
        {
            var grid = new Grid { Margin = new Thickness(0, header ? 0 : 2, 0, header ? 6 : 2) };
            for (var i = 0; i < cells.Length; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = i == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[Math.Min(i, widths.Length - 1)])
                });

            for (var i = 0; i < cells.Length; i++)
            {
                var text = new TextBlock
                {
                    Text = cells[i],
                    FontSize = header ? 11 : 12,
                    FontWeight = header ? FontWeights.Normal : FontWeights.Normal,
                    Margin = new Thickness(4, 0, 4, 0),
                    TextAlignment = i == 0 ? TextAlignment.Right : TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = Brush(header ? "MutedBrush" : "TextBrush")
                };
                Grid.SetColumn(text, i);
                grid.Children.Add(text);
            }
            return grid;
        }

        private List<string[]> Rows(IEnumerable<NameTotal> source, Func<NameTotal, string[]> shape)
        {
            var rows = new List<string[]>();
            var search = Search;
            foreach (var item in source)
            {
                if (search.Length > 0 && (item.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                rows.Add(shape(item));
            }
            return rows;
        }

        private void BuildSales(StackPanel panel)
        {
            Figures(panel, new string[][]
            {
                new[] { "إجمالي المبيعات", Money.FormatWithCurrency(ReportRepo.SalesTotal(From, To)) },
                new[] { "الفواتير", ReportRepo.InvoiceCount(From, To).ToString(CultureInfo.InvariantCulture) },
                new[] { "الخصم", Money.FormatWithCurrency(ReportRepo.DiscountTotal(From, To)) },
                new[] { "النقدي", Money.FormatWithCurrency(ReportRepo.CashTotal(From, To)) },
                new[] { "التحويل", Money.FormatWithCurrency(ReportRepo.TransferTotal(From, To)) }
            });

            Table(panel, "المبيعات حسب القسم", new[] { "القسم", "الكمية", "الإجمالي" },
                Rows(ReportRepo.SalesByCategory(From, To), r => new[] { r.Name, Money.Qty(r.Quantity), Money.FormatWithCurrency(r.Total) }),
                new double[] { 110, 120 }, "لا توجد مبيعات في هذه الفترة.");

            Table(panel, "المبيعات حسب الطاولة", new[] { "الطاولة", "الفواتير", "الإجمالي" },
                Rows(ReportRepo.SalesByTable(From, To), r => new[] { r.Name, Money.Qty(r.Quantity), Money.FormatWithCurrency(r.Total) }),
                new double[] { 110, 120 }, "لا توجد مبيعات على الطاولات في هذه الفترة.");
        }

        private void BuildProducts(StackPanel panel)
        {
            var rows = Rows(ReportRepo.SalesByItem(From, To, 300), r => new[] { r.Name, Money.Qty(r.Quantity), Money.FormatWithCurrency(r.Total) });
            var total = 0m;
            foreach (var item in ReportRepo.SalesByItem(From, To, 300)) total += item.Total;
            Figures(panel, new string[][]
            {
                new[] { "الأصناف المباعة", ReportRepo.SalesByItem(From, To, 500).Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "إجمالي قيمة المبيعات", Money.FormatWithCurrency(total) }
            });
            Table(panel, "المنتجات", new[] { "الصنف", "الكمية", "الإجمالي" }, rows,
                new double[] { 110, 120 }, "لا توجد أصناف مباعة في هذه الفترة.");
        }

        private void BuildReturns(StackPanel panel)
        {
            Figures(panel, new string[][]
            {
                new[] { "قيمة المرتجعات", Money.FormatWithCurrency(ReportRepo2.ReturnsTotal(From, To)) },
                new[] { "عدد الفواتير المرتجعة", ReportRepo2.ReturnsCount(From, To).ToString(CultureInfo.InvariantCulture) }
            });
            Table(panel, "المرتجعات حسب الصنف", new[] { "الصنف", "الكمية", "القيمة" },
                Rows(ReportRepo2.ReturnsByItem(From, To), r => new[] { r.Name, Money.Qty(r.Quantity), Money.FormatWithCurrency(r.Total) }),
                new double[] { 110, 120 }, "لا توجد مرتجعات في هذه الفترة.");
        }

        private void BuildCustomers(StackPanel panel)
        {
            Table(panel, "العملاء", new[] { "العميل", "الفواتير", "الإجمالي" },
                Rows(ReportRepo2.CustomersIn(From, To), r => new[] { r.Name, Money.Qty(r.Quantity), Money.FormatWithCurrency(r.Total) }),
                new double[] { 110, 120 }, "لا توجد فواتير باسم عميل في هذه الفترة.");
        }

        private void BuildExpenses(StackPanel panel)
        {
            Figures(panel, new string[][]
            {
                new[] { "إجمالي المصروفات", Money.FormatWithCurrency(ExpenseRepo.Total(From, To)) },
                new[] { "عدد المصروفات", ExpenseRepo.Filter(From, To, null, null).Count.ToString(CultureInfo.InvariantCulture) }
            });
            Table(panel, "المصروفات حسب النوع", new[] { "النوع", "العدد", "الإجمالي" },
                Rows(ExpenseRepo.TotalsByCategory(From, To), r => new[] { r.Name, Money.Qty(r.Quantity), Money.FormatWithCurrency(r.Total) }),
                new double[] { 110, 120 }, "لا توجد مصروفات في هذه الفترة.");
        }

        private void BuildPayroll(StackPanel panel)
        {
            var rows = ReportRepo2.PayrollByUser(From, To);
            var salaries = 0m;
            var advances = 0m;
            foreach (var row in rows) { salaries += row.Total; advances += row.Quantity; }
            Figures(panel, new string[][]
            {
                new[] { "الرواتب", Money.FormatWithCurrency(salaries) },
                new[] { "السلف", Money.FormatWithCurrency(advances) },
                new[] { "الصافي", Money.FormatWithCurrency(salaries - advances) }
            });
            Table(panel, "الرواتب حسب الموظف", new[] { "الموظف", "السلف", "الراتب" },
                Rows(rows, r => new[] { r.Name, Money.FormatWithCurrency(r.Quantity), Money.FormatWithCurrency(r.Total) }),
                new double[] { 110, 120 }, "لا توجد رواتب أو سلف في هذه الفترة.");
        }

        private void BuildStock(StackPanel panel)
        {
            var materials = MaterialRepo.All(false);
            var search = Search;
            Figures(panel, new string[][]
            {
                new[] { "عدد المواد", materials.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "قيمة المخزون", Money.FormatWithCurrency(MaterialRepo.TotalValue()) }
            });

            var rows = new List<string[]>();
            foreach (var material in materials)
            {
                if (search.Length > 0 && (material.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                rows.Add(new[]
                {
                    material.Name,
                    Money.Qty(material.Stock) + " " + material.Unit,
                    Money.FormatWithCurrency(material.Stock * material.Cost)
                });
            }
            Table(panel, "المخزون الحالي", new[] { "المادة", "الرصيد", "القيمة" }, rows,
                new double[] { 110, 120 }, "لا توجد مواد مسجلة.");
        }

        private void BuildDaily(StackPanel panel)
        {
            var days = TreasuryBookRepo.Days(From, To);
            var rows = new List<string[]>();
            decimal cash = 0m, transfer = 0m, expenses = 0m;
            foreach (var day in days)
            {
                cash += day.Cash;
                transfer += day.Transfer;
                expenses += day.Expenses;
                rows.Add(new[]
                {
                    day.BusinessDate,
                    Money.FormatWithCurrency(day.Cash),
                    Money.FormatWithCurrency(day.Transfer),
                    Money.FormatWithCurrency(day.Expenses),
                    Money.FormatWithCurrency(day.Net)
                });
            }
            Figures(panel, new string[][]
            {
                new[] { "النقدي", Money.FormatWithCurrency(cash) },
                new[] { "التحويل", Money.FormatWithCurrency(transfer) },
                new[] { "المصروفات", Money.FormatWithCurrency(expenses) },
                new[] { "الصافي", Money.FormatWithCurrency(cash + transfer - expenses) }
            });
            Table(panel, "الإيراد اليومي", new[] { "اليوم", "النقدي", "التحويل", "المصروفات", "الصافي" }, rows,
                new double[] { 100, 100, 100, 100 }, "لا توجد حركة في هذه الفترة.");
        }

        private void BuildFinance(StackPanel panel)
        {
            var summary = ReportRepo2.Finance(From, To);
            Figures(panel, new string[][]
            {
                new[] { "المبيعات", Money.FormatWithCurrency(summary.Sales) },
                new[] { "المرتجعات", Money.FormatWithCurrency(summary.Returns) },
                new[] { "المصروفات", Money.FormatWithCurrency(summary.Expenses) },
                new[] { "الرواتب والسلف", Money.FormatWithCurrency(summary.Payroll) },
                new[] { "دفعات الموردين", Money.FormatWithCurrency(summary.SupplierPayments) }
            });
            Figures(panel, new string[][]
            {
                new[] { "داخل الخزنة", Money.FormatWithCurrency(summary.TreasuryIn) },
                new[] { "خارج الخزنة", Money.FormatWithCurrency(summary.TreasuryOut) },
                new[] { "استلام المدير", Money.FormatWithCurrency(summary.ManagerReceipts) },
                new[] { "رصيد الخزنة الآن", Money.FormatWithCurrency(summary.TreasuryBalance) }
            });

            var rows = new List<string[]>();
            foreach (var move in TreasuryRepo.Between(From, To))
                rows.Add(new[]
                {
                    move.BusinessDate,
                    string.Equals(move.Kind, "in", StringComparison.OrdinalIgnoreCase) ? "إيداع" : "سحب",
                    move.Reason ?? "",
                    Money.FormatWithCurrency(string.Equals(move.Kind, "in", StringComparison.OrdinalIgnoreCase) ? move.Amount : -move.Amount)
                });
            Table(panel, "حركات الخزنة", new[] { "اليوم", "النوع", "البيان", "المبلغ" }, rows,
                new double[] { 70, 160, 120 }, "لا توجد حركات خزنة في هذه الفترة.");
        }

        private void BuildConsumptionByUser(StackPanel panel)
        {
            var rows = ReportRepo2.ConsumptionByUser(From, To);
            var total = 0m;
            foreach (var row in rows) total += row.Total;
            Figures(panel, new string[][] { new[] { "قيمة الاستهلاك", Money.FormatWithCurrency(total) } });
            Table(panel, "استهلاك الموظفين", new[] { "الموظف", "الكمية", "القيمة" },
                Rows(rows, r => new[] { r.Name, Money.Qty(r.Quantity), Money.FormatWithCurrency(r.Total) }),
                new double[] { 110, 120 }, "لا يوجد استهلاك مسجل في هذه الفترة.");
        }

        private void BuildConsumptionByMaterial(StackPanel panel)
        {
            Table(panel, "استهلاك المواد", new[] { "المادة", "الكمية", "القيمة" },
                Rows(ReportRepo2.ConsumptionByMaterial(From, To), r => new[] { r.Name, Money.Qty(r.Quantity), Money.FormatWithCurrency(r.Total) }),
                new double[] { 110, 120 }, "لا يوجد استهلاك مواد في هذه الفترة.");
        }

        private void BuildShifts(StackPanel panel)
        {
            var shifts = ReportRepo2.ShiftsIn(From, To, Search, null);
            var rows = new List<string[]>();
            decimal sales = 0m, cash = 0m, transfer = 0m, expenses = 0m;
            foreach (var shift in shifts)
            {
                sales += shift.Sales;
                cash += shift.Cash;
                transfer += shift.Transfer;
                expenses += shift.Expenses;
                rows.Add(new[]
                {
                    shift.BusinessDate + " · " + shift.CashierName,
                    Money.FormatWithCurrency(shift.Sales),
                    Money.FormatWithCurrency(shift.Cash),
                    Money.FormatWithCurrency(shift.Transfer),
                    Money.FormatWithCurrency(shift.Expenses)
                });
            }
            Figures(panel, new string[][]
            {
                new[] { "الورديات", shifts.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "المبيعات", Money.FormatWithCurrency(sales) },
                new[] { "النقدي", Money.FormatWithCurrency(cash) },
                new[] { "التحويل", Money.FormatWithCurrency(transfer) },
                new[] { "المصروفات", Money.FormatWithCurrency(expenses) }
            });
            Table(panel, "الورديات", new[] { "الوردية", "المبيعات", "النقدي", "التحويل", "المصروفات" }, rows,
                new double[] { 100, 90, 90, 90 }, "لا توجد ورديات في هذه الفترة. التفاصيل الكاملة في صفحة تقرير الورديات.");
        }

        /// <summary>How many tabs this user may see, for the self test renders.</summary>
        public int TabCountForRender { get { return ReportTabs.Items.Count; } }

        /// <summary>Opens one tab for the self test renders.</summary>
        public void ShowTabForRender(int index)
        {
            Load();
            if (index >= 0 && index < ReportTabs.Items.Count) ReportTabs.SelectedIndex = index;
            BuildTab(ReportTabs.SelectedIndex);
        }

        private void Filter_Changed(object sender, TextChangedEventArgs e)
        {
            if (_building || !IsLoaded) return;
            BuildTab(ReportTabs.SelectedIndex);
        }

        private void Tabs_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_building || !IsLoaded) return;
            BuildTab(ReportTabs.SelectedIndex);
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var file = MonthlyRepo.Export(MonthlyRepo.Months(BusinessDate.Today(DateTime.Now), 12));
                Messages.Notice("تم تصدير التقرير الشهري إلى " + file);
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر التصدير", ex.Message);
            }
        }
    }
}
