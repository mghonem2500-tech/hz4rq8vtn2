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
    /// السجلات: the operations log in one place, read by date, user, section and text, with the
    /// slow-query section saying plainly that the program does not measure query time yet.
    /// It is a page of its own, not a corner of settings.
    /// </summary>
    public partial class LogsView : UserControl
    {
        private bool _loading;
        private List<string> _sections = new List<string>();

        public LogsView()
        {
            InitializeComponent();
            _loading = true;
            SectionBox.Items.Add("كل الأقسام");
            SectionBox.SelectedIndex = 0;
            var today = BusinessDate.Today(DateTime.Now);
            FromBox.Text = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ToBox.Text = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            _loading = false;
            Loaded += (s, e) => Refresh();
        }

        private string From { get { return (FromBox.Text ?? "").Trim(); } }
        private string To { get { return (ToBox.Text ?? "").Trim(); } }
        private string User { get { return (UserBox.Text ?? "").Trim(); } }
        private string Search { get { return (SearchBox.Text ?? "").Trim(); } }

        private string Section
        {
            get
            {
                var index = SectionBox.SelectedIndex;
                return index > 0 && index - 1 < _sections.Count ? _sections[index - 1] : "";
            }
        }

        public void Refresh()
        {
            if (RowsPanel == null) return;
            if (string.IsNullOrWhiteSpace(FromBox.Text)) FromBox.Text = BusinessDate.Key();
            if (string.IsNullOrWhiteSpace(ToBox.Text)) ToBox.Text = BusinessDate.Key();

            LoadSections();

            RowsPanel.Children.Clear();
            var rows = AuditRepo.Query(From, To, User, Section, Search, 500);

            HintText.Text = "من " + From + " إلى " + To;
            CountText.Text = rows.Count == 0
                ? "لا توجد عمليات مسجَّلة بهذه التصفية."
                : rows.Count.ToString(CultureInfo.InvariantCulture) + " عملية · أحدثها " +
                  rows[0].At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

            if (rows.Count == 0)
            {
                RowsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد عمليات في هذه الفترة. غيّر التاريخ أو القسم أو البحث.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            RowsPanel.Children.Add(Row(new[] { "التاريخ", "المستخدم", "القسم", "الحركة", "التفاصيل" }, true));
            foreach (var row in rows)
                RowsPanel.Children.Add(Row(new[]
                {
                    row.At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    row.UserName ?? "",
                    AuditRepo.SectionLabel(row.Section),
                    AuditRepo.ActionLabel(row.Action),
                    row.Details ?? ""
                }, false));
            ListRows.Shade(RowsPanel);
        }

        private void LoadSections()
        {
            var sections = AuditRepo.Sections();
            if (sections.Count == _sections.Count && sections.SequenceEqual(_sections)) return;

            var selected = Section;
            _loading = true;
            _sections = sections;
            SectionBox.Items.Clear();
            SectionBox.Items.Add("كل الأقسام");
            foreach (var section in sections) SectionBox.Items.Add(AuditRepo.SectionLabel(section));
            var index = string.IsNullOrEmpty(selected) ? 0 : sections.IndexOf(selected) + 1;
            SectionBox.SelectedIndex = index < 0 ? 0 : index;
            _loading = false;
        }

        private Grid Row(string[] cells, bool header)
        {
            var widths = new[] { 118, 120, 130, 90 };
            var grid = new Grid { Margin = new Thickness(0, header ? 0 : 2, 0, header ? 6 : 2) };
            for (var i = 0; i < cells.Length; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = i == cells.Length - 1
                        ? new GridLength(1, GridUnitType.Star)
                        : new GridLength(widths[Math.Min(i, widths.Length - 1)])
                });

            for (var i = 0; i < cells.Length; i++)
            {
                var text = new TextBlock
                {
                    Text = cells[i],
                    FontSize = header ? 11 : 12,
                    Margin = new Thickness(4, 0, 4, 0),
                    TextAlignment = i == 0 || i == 1 || i == cells.Length - 1 ? TextAlignment.Right : TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource(header ? "MutedBrush" : "TextBrush")
                };
                Grid.SetColumn(text, i);
                grid.Children.Add(text);
            }
            return grid;
        }

        private void Filter_Changed(object sender, TextChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }

        private void Section_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }
    }
}
