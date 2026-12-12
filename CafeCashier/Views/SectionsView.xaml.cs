using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// The floor plan: which sections exist, which tables sit in them, and taking a table off the
    /// floor without losing a single sale it already made.
    /// </summary>
    public partial class SectionsView : UserControl
    {
        private string _section;
        private CafeTable _editing;

        public SectionsView()
        {
            InitializeComponent();
        }

        public void Load()
        {
            var sections = TableRepo.Sections();
            _section = sections.Count > 0 ? sections[0] : null;
            BuildSections();
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private void BuildSections()
        {
            SectionPanel.Children.Clear();
            var sections = TableRepo.Sections();
            if (sections.Count == 0)
            {
                Hint.Text = "لا توجد أقسام. أضف قسماً أولاً.";
                BuildTables();
                return;
            }
            if (_section == null || !sections.Contains(_section)) _section = sections[0];

            foreach (var name in sections)
            {
                var isSelected = name == _section;
                var count = Db.ScalarInt("SELECT COUNT(*) FROM cafe_tables WHERE section = @p0 AND is_active = 1", name);
                var button = new Button
                {
                    Style = Application.Current.TryFindResource(isSelected ? "PrimaryButton" : "GhostButton") as Style,
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(12, 9, 12, 9),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var title = new TextBlock
                {
                    Text = name,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brush(isSelected ? "InkBrush" : "TextBrush")
                };
                var tally = new TextBlock
                {
                    Text = ArabicWords.Tables(count),
                    FontSize = 12,
                    Margin = new Thickness(10, 0, 0, 0),
                    Foreground = Brush(isSelected ? "InkBrush" : "MutedBrush")
                };
                Grid.SetColumn(tally, 1);
                row.Children.Add(title);
                row.Children.Add(tally);
                button.Content = row;

                var target = name;
                button.Click += delegate
                {
                    _section = target;
                    SectionNameBox.Text = target;
                    BuildSections();
                };
                SectionPanel.Children.Add(button);
            }

            SectionNameBox.Text = _section;
            SectionPicker.Items.Clear();
            foreach (var name in sections) SectionPicker.Items.Add(name);
            SectionPicker.SelectedItem = _section;
            BuildTables();
        }

        private void BuildTables()
        {
            TablePanel.Children.Clear();
            if (string.IsNullOrEmpty(_section))
            {
                TablesTitle.Text = "الترابيزات";
                return;
            }

            TablesTitle.Text = "ترابيزات " + _section;
            var tables = TableRepo.AllWithInactive().FindAll(t => t.Section == _section);
            if (tables.Count == 0)
            {
                TablePanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد ترابيزات في هذا القسم.",
                    FontSize = 13,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var table in tables)
            {
                var card = new Border
                {
                    Background = Brush("SurfaceAltBrush"),
                    BorderBrush = Brush("BorderBrush2"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new StackPanel();
                text.Children.Add(new TextBlock
                {
                    Text = table.Name,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brush("TextBrush")
                });
                text.Children.Add(new TextBlock
                {
                    Text = ArabicWords.Chairs(table.Capacity) + (table.IsActive ? "" : " · موقوفة"),
                    FontSize = 12,
                    Foreground = Brush(table.IsActive ? "MutedBrush" : "MutedBrush")
                });

                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var edit = new Button
                {
                    Content = "تعديل",
                    Style = Application.Current.TryFindResource("GhostButton") as Style,
                    Padding = new Thickness(12, 6, 12, 6)
                };
                var target = table;
                edit.Click += delegate
                {
                    _editing = target;
                    TableNameBox.Text = target.Name;
                    CapacityBox.Text = target.Capacity.ToString();
                    if (!string.IsNullOrEmpty(target.Section)) SectionPicker.SelectedItem = target.Section;
                    SaveTableButton.IsEnabled = true;
                };

                var toggle = new Button
                {
                    Content = table.IsActive ? "إيقاف" : "تشغيل",
                    Style = Application.Current.TryFindResource("GhostButton") as Style,
                    Padding = new Thickness(12, 6, 12, 6),
                    Margin = new Thickness(6, 0, 0, 0)
                };
                toggle.Click += delegate { ToggleTable(target); };

                actions.Children.Add(edit);
                actions.Children.Add(toggle);
                Grid.SetColumn(actions, 1);

                row.Children.Add(text);
                row.Children.Add(actions);
                card.Child = row;
                TablePanel.Children.Add(card);
            }
        }

        private void ToggleTable(CafeTable table)
        {
            try
            {
                if (table.IsActive)
                {
                    if (!Messages.Ask("إيقاف الترابيزة",
                            "هتختفي " + table.Name + " من قائمة الترابيزات. الفواتير القديمة بتاعتها تفضل زي ما هي.",
                            "إيقاف", "رجوع")) return;
                    TableRepo.DeactivateTable(table.Id);
                }
                else
                {
                    TableRepo.ActivateTable(table.Id);
                }
                BuildSections();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر التغيير", ex.Message);
            }
        }

        private void AddSection_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                TableRepo.AddSection(SectionNameBox.Text);
                _section = SectionNameBox.Text.Trim();
                SectionNameBox.Text = "";
                BuildSections();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر إضافة القسم", ex.Message);
            }
        }

        private void RenameSection_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_section)) return;
            try
            {
                var name = SectionNameBox.Text.Trim();
                TableRepo.RenameSection(_section, name);
                _section = name;
                BuildSections();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تعديل القسم", ex.Message);
            }
        }

        private void DeleteSection_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_section)) return;
            try
            {
                if (!Messages.Ask("حذف القسم", "حذف قسم " + _section + "؟", "حذف", "رجوع")) return;
                TableRepo.DeleteSection(_section);
                _section = null;
                BuildSections();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر حذف القسم", ex.Message);
            }
        }

        private void AddTable_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_section))
            {
                Messages.Warn("القسم", "اختر قسماً أولاً.");
                return;
            }
            try
            {
                int capacity;
                if (!int.TryParse((CapacityBox.Text ?? "").Trim(), out capacity) || capacity < 1) capacity = 4;
                TableRepo.AddTable(TableNameBox.Text, _section, capacity, "regular");
                TableNameBox.Text = "";
                BuildSections();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر إضافة الترابيزة", ex.Message);
            }
        }

        private void SaveTable_Click(object sender, RoutedEventArgs e)
        {
            if (_editing == null) return;
            try
            {
                int capacity;
                if (!int.TryParse((CapacityBox.Text ?? "").Trim(), out capacity) || capacity < 1) capacity = _editing.Capacity;
                var target = SectionPicker.SelectedItem as string;
                if (string.IsNullOrEmpty(target)) target = _section;
                // Moving a table to another section is an edit, never a delete: the sales it already
                // made stay attached to it.
                TableRepo.UpdateTable(_editing.Id, TableNameBox.Text, target, capacity, _editing.SortOrder);
                _editing = null;
                SaveTableButton.IsEnabled = false;
                TableNameBox.Text = "";
                _section = target;
                BuildSections();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر حفظ الترابيزة", ex.Message);
            }
        }
    }
}
