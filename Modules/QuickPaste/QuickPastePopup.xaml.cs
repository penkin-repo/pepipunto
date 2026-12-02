using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pepipunto.Models;

namespace Pepipunto.Modules.QuickPaste
{
    /// <summary>
    /// Элемент списка в попапе: папка или готовая фраза.
    /// Класс публичный: WPF-биндинги в шаблонах надёжно работают только с публичными типами.
    /// </summary>
    public sealed class PopupItem
    {
        public int Number { get; set; }
        public string Title { get; set; }
        public string Text { get; set; }
        public bool IsFolder { get; set; }
        public List<PopupItem> Children { get; set; }

        public PopupItem()
        {
            Title = string.Empty;
            Text = string.Empty;
            Children = new List<PopupItem>();
        }

        /// <summary>
        /// Число вложенных записей — показывается у папок справа от названия.
        /// </summary>
        public int FolderCount
        {
            get { return Children != null ? Children.Count : 0; }
        }
    }

    /// <summary>
    /// Компактное окно быстрых фраз (аналог Flash Paste).
    /// Цифры выбирают элемент мгновенно: 1 — первая папка/фраза, 11 — одиннадцатая.
    /// Навигация: стрелки, Enter, Esc; поиск по всем фразам.
    /// </summary>
    public partial class QuickPastePopup : Window
    {
        private const int DigitTimeoutMs = 550;
        private const int MaxSearchResults = 60;

        private sealed class Level
        {
            public List<PopupItem> Items;
            public string Title;
            public bool IsRoot;
        }

        private readonly List<PopupItem> _root = new List<PopupItem>();
        private readonly List<Level> _stack = new List<Level>();
        private readonly DispatcherTimer _digitTimer;

        private Level _current;
        private List<PopupItem> _items = new List<PopupItem>();
        private string _digits = string.Empty;
        private bool _suppressSearchChange;
        private bool _suppressDeactivate = true;
        private bool _suppressPreviewUpdate;
        private bool _activating;
        private bool _restoreFocusOnClose = true;
        private PopupItem _previewItem;

        /// <summary>
        /// Пользователь выбрал фразу — её нужно вставить в предыдущее окно.
        /// </summary>
        public event EventHandler<string> InsertRequested;

        /// <summary>
        /// Нужно ли вернуть фокус предыдущему окну при закрытии (false — пользователь ушёл сам).
        /// </summary>
        public bool RestoreFocusOnClose
        {
            get { return _restoreFocusOnClose; }
        }

        public QuickPastePopup(List<QuickPhraseNode> rootNodes, List<ClipboardEntry> history)
        {
            InitializeComponent();

            BuildRoot(rootNodes, history);

            _digitTimer = new DispatcherTimer();
            _digitTimer.Interval = TimeSpan.FromMilliseconds(DigitTimeoutMs);
            _digitTimer.Tick += DigitTimer_Tick;

            _current = new Level { Items = _root, Title = "Быстрые фразы", IsRoot = true };
            RefreshList(_current, true);
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            FocusSearch();

            // Первые доли секунды после показа окно может получить Deactivated из-за
            // переключения фокуса между процессами — не закрываемся на это.
            DispatcherTimer warmup = new DispatcherTimer();
            warmup.Interval = TimeSpan.FromMilliseconds(250);
            warmup.Tick += (s, args) =>
            {
                warmup.Stop();
                _suppressDeactivate = false;
            };
            warmup.Start();
        }

        /// <summary>
        /// Ставит клавиатурный курсор в строку поиска. Вызывается после того, как
        /// контроллер принудительно передал окну фокус на уровне Win32.
        /// </summary>
        public void FocusSearch()
        {
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            if (_suppressDeactivate || _activating)
                return;

            // Пользователь переключился в другое окно — закрываемся, фокус не забираем
            _restoreFocusOnClose = false;
            Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_activating)
            {
                e.Handled = true;
                return;
            }

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

            // Ctrl + U — повторное нажатие закрывает окошко
            if (ctrl && !alt && e.Key == Key.U)
            {
                e.Handled = true;
                Close();
                return;
            }

            if (ctrl || alt)
                return;

            switch (e.Key)
            {
                case Key.Escape:
                    e.Handled = true;
                    GoBack();
                    return;

                case Key.Left:
                    e.Handled = true;
                    GoBack();
                    return;

                case Key.Right:
                case Key.Enter:
                    e.Handled = true;
                    ActivateSelected();
                    return;

                case Key.Up:
                    e.Handled = true;
                    MoveSelection(-1);
                    return;

                case Key.Down:
                    e.Handled = true;
                    MoveSelection(1);
                    return;

                case Key.Back:
                    if (SearchBox.Text.Length == 0)
                    {
                        e.Handled = true;
                        GoBack();
                    }
                    return;
            }

            int digit = GetDigit(e.Key);
            if (digit >= 0 && SearchBox.Text.Length == 0)
            {
                e.Handled = true;
                HandleDigit(digit);
            }
        }

        /// <summary>
        /// Цифра на цифровой строке или на цифровом блоке, иначе -1.
        /// </summary>
        private static int GetDigit(Key key)
        {
            if (key >= Key.D0 && key <= Key.D9)
                return (int)key - (int)Key.D0;

            if (key >= Key.NumPad0 && key <= Key.NumPad9)
                return (int)key - (int)Key.NumPad0;

            return -1;
        }

        private void HandleDigit(int digit)
        {
            if (_items.Count == 0 || _activating)
                return;

            _digits += digit.ToString();
            if (_digits.Length > 3)
                _digits = _digits.Substring(_digits.Length - 3);

            ShowDigits();
            _digitTimer.Stop();

            if (_digits.Length == 1)
            {
                // Пунктов не больше девяти — номер однозначный, можно вставлять сразу
                if (_items.Count <= 9)
                {
                    ResolveDigits();
                    return;
                }

                _digitTimer.Start();
                return;
            }

            // Двух цифр достаточно, если индекс заведомо не может быть трёхзначным
            if (_digits.Length == 2 && _items.Count < 100)
            {
                ResolveDigits();
                return;
            }

            if (_digits.Length >= 3)
            {
                ResolveDigits();
                return;
            }

            _digitTimer.Start();
        }

        private void DigitTimer_Tick(object sender, EventArgs e)
        {
            ResolveDigits();
        }

        private void ResolveDigits()
        {
            _digitTimer.Stop();

            int number;
            bool parsed = int.TryParse(_digits, out number);
            ResetDigits();

            if (!parsed || number < 1 || number > _items.Count)
                return;

            Activate(_items[number - 1]);
        }

        private void ShowDigits()
        {
            DigitsText.Text = _digits;
            DigitsBadge.Visibility = Visibility.Visible;
        }

        private void ResetDigits()
        {
            _digits = string.Empty;
            DigitsText.Text = string.Empty;
            DigitsBadge.Visibility = Visibility.Collapsed;
        }

        private void MoveSelection(int delta)
        {
            if (_items.Count == 0)
                return;

            int index = ItemsList.SelectedIndex + delta;
            if (index < 0)
                index = 0;
            if (index >= _items.Count)
                index = _items.Count - 1;

            ItemsList.SelectedIndex = index;
            ItemsList.ScrollIntoView(_items[index]);
        }

        private void ActivateSelected()
        {
            PopupItem item = ItemsList.SelectedItem as PopupItem;
            if (item == null && _items.Count > 0)
                item = _items[0];

            Activate(item);
        }

        private void Activate(PopupItem item)
        {
            if (item == null || _activating)
                return;

            if (item.IsFolder)
            {
                _stack.Add(_current);
                _current = new Level { Items = item.Children, Title = item.Title, IsRoot = false };
                RefreshList(_current, true);
                if (_items.Count > 0)
                {
                    ItemsList.SelectedIndex = 0;
                    ItemsList.ScrollIntoView(_items[0]);
                }
                return;
            }

            // Фраза: сразу отдаём текст контроллеру — он закроет попап и вставит текст
            _activating = true;
            EventHandler<string> handler = InsertRequested;
            if (handler != null)
            {
                handler(this, item.Text);
            }
            else
            {
                Close();
            }
        }

        private void GoBack()
        {
            if (SearchBox.Text.Length > 0)
            {
                SearchBox.Clear();
                return;
            }

            if (_stack.Count == 0)
            {
                Close();
                return;
            }

            _current = _stack[_stack.Count - 1];
            _stack.RemoveAt(_stack.Count - 1);
            RefreshList(_current, true);
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            PlaceholderText.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_suppressSearchChange || _activating)
                return;

            ResetDigits();

            string query = SearchBox.Text.Trim();
            if (query.Length == 0)
            {
                RefreshList(_current, false);
                return;
            }

            List<PopupItem> results = new List<PopupItem>();
            SearchInto(_root, query, results);

            _items = results;
            AssignNumbers(_items);
            SetItemsSource(_items);

            BreadcrumbText.Text = "Поиск: " + results.Count + " совпадений";
            CountText.Text = string.Empty;

            if (_items.Count > 0)
            {
                ItemsList.SelectedIndex = 0;
                ItemsList.ScrollIntoView(_items[0]);
            }
            else
            {
                ItemsList.SelectedIndex = -1;
            }

            ShowPreviewForSelection();
        }

        private static void SearchInto(List<PopupItem> items, string query, List<PopupItem> results)
        {
            if (items == null)
                return;

            for (int i = 0; i < items.Count; i++)
            {
                if (results.Count >= MaxSearchResults)
                    return;

                PopupItem item = items[i];
                if (item == null)
                    continue;

                bool matches =
                    (item.Title != null && item.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!item.IsFolder && item.Text != null && item.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);

                if (matches)
                    results.Add(item);

                if (item.IsFolder)
                    SearchInto(item.Children, query, results);
            }
        }

        private void ItemsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            DependencyObject source = e.OriginalSource as DependencyObject;
            while (source != null && !(source is ListBoxItem))
            {
                source = VisualTreeHelper.GetParent(source);
            }

            ListBoxItem container = source as ListBoxItem;
            if (container == null)
                return;

            PopupItem item = container.DataContext as PopupItem;
            Activate(item);
            e.Handled = true;
        }

        private void Item_MouseEnter(object sender, MouseEventArgs e)
        {
            ListBoxItem container = sender as ListBoxItem;
            if (container == null)
                return;

            PopupItem item = container.DataContext as PopupItem;
            if (item == null)
                return;

            // Наведение сразу выделяет строку, чтобы стрелки продолжали с этого места
            int index = _items.IndexOf(item);
            if (index >= 0 && ItemsList.SelectedIndex != index)
            {
                _suppressPreviewUpdate = true;
                try
                {
                    ItemsList.SelectedIndex = index;
                }
                finally
                {
                    _suppressPreviewUpdate = false;
                }
            }

            ShowPreview(item, container);
        }

        /// <summary>
        /// Стрелками вверх/вниз выбранная строка меняется — превью идёт за ней.
        /// </summary>
        private void ItemsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPreviewUpdate || _activating)
                return;

            PopupItem item = ItemsList.SelectedItem as PopupItem;
            if (item == null)
            {
                HidePreview();
                return;
            }

            ShowPreview(item, GetContainer(item));
        }

        private ListBoxItem GetContainer(PopupItem item)
        {
            if (item == null)
                return null;

            return ItemsList.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
        }

        /// <summary>
        /// Показывает превью у правого края строки. Превью не скрывается при уходе
        /// курсора: окно попапа меняет высоту и переезжает под курсором, из-за чего
        /// MouseLeave срабатывал ложно и всплывашка мигала.
        /// </summary>
        private void ShowPreview(PopupItem item, ListBoxItem target)
        {
            if (item == null)
            {
                HidePreview();
                return;
            }

            if (!ReferenceEquals(item, _previewItem))
            {
                if (item.IsFolder)
                {
                    FillFolderPreview(item);
                }
                else
                {
                    FillTextPreview(item);
                }

                _previewItem = item;
            }

            PreviewPopup.PlacementTarget = target != null ? (UIElement)target : ItemsList;
            PreviewPopup.IsOpen = true;
        }

        private void HidePreview()
        {
            _previewItem = null;

            if (PreviewPopup == null)
                return;

            PreviewPopup.IsOpen = false;
            PreviewPopup.PlacementTarget = null;
        }

        private void FillTextPreview(PopupItem item)
        {
            string text = item.Text ?? string.Empty;
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');

            int lines = 1;
            for (int i = 0; i < normalized.Length; i++)
            {
                if (normalized[i] == '\n')
                    lines++;
            }

            PreviewTitle.Text = string.IsNullOrWhiteSpace(item.Title) ? "Без названия" : item.Title;
            PreviewBody.Text = TruncatePreview(normalized);
            PreviewFooter.Text = string.Format("{0} симв. · {1} {2}", text.Length, lines, Plural(lines, "строка", "строки", "строк"));
        }

        private void FillFolderPreview(PopupItem item)
        {
            List<PopupItem> children = item.Children ?? new List<PopupItem>();
            const int maxShown = 8;

            PreviewTitle.Text = string.IsNullOrWhiteSpace(item.Title) ? "Папка" : item.Title;

            if (children.Count == 0)
            {
                PreviewBody.Text = "Пусто";
                PreviewFooter.Text = "Папка · 0 элементов";
                return;
            }

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < children.Count && i < maxShown; i++)
            {
                if (i > 0)
                    builder.Append('\n');

                PopupItem child = children[i];
                builder.Append(i + 1);
                builder.Append(". ");
                builder.Append(child == null || string.IsNullOrWhiteSpace(child.Title) ? "Без названия" : child.Title);
            }

            if (children.Count > maxShown)
            {
                builder.Append('\n');
                builder.Append("… и ещё ");
                builder.Append(children.Count - maxShown);
            }

            PreviewBody.Text = builder.ToString();
            PreviewFooter.Text = string.Format("Папка · {0} {1}", children.Count, Plural(children.Count, "элемент", "элемента", "элементов"));
        }

        /// <summary>
        /// Обрезает длинный текст для превью: не больше 400 символов и 10 строк.
        /// </summary>
        private static string TruncatePreview(string text)
        {
            const int maxChars = 400;
            const int maxLines = 10;

            string result = text;
            if (result.Length > maxChars)
            {
                result = result.Substring(0, maxChars).TrimEnd() + "…";
            }

            int lines = 0;
            for (int i = 0; i < result.Length; i++)
            {
                if (result[i] != '\n')
                    continue;

                lines++;
                if (lines >= maxLines)
                {
                    return result.Substring(0, i).TrimEnd() + "\n…";
                }
            }

            return result;
        }

        private static string Plural(int count, string one, string few, string many)
        {
            int mod100 = count % 100;
            int mod10 = count % 10;

            if (mod100 >= 11 && mod100 <= 14)
                return many;
            if (mod10 == 1)
                return one;
            if (mod10 >= 2 && mod10 <= 4)
                return few;
            return many;
        }

        private void RefreshList(Level level, bool resetSearch)
        {
            ResetDigits();

            if (resetSearch)
            {
                _suppressSearchChange = true;
                SearchBox.Clear();
                PlaceholderText.Visibility = Visibility.Visible;
                _suppressSearchChange = false;
            }

            _items = level.Items ?? new List<PopupItem>();
            AssignNumbers(_items);
            SetItemsSource(_items);

            BreadcrumbText.Text = level.IsRoot ? "Быстрые фразы" : level.Title;
            CountText.Text = _items.Count.ToString();

            if (_items.Count > 0)
            {
                ItemsList.SelectedIndex = 0;
                ItemsList.ScrollIntoView(_items[0]);
            }
            else
            {
                ItemsList.SelectedIndex = -1;
            }

            ShowPreviewForSelection();
        }

        /// <summary>
        /// Превью показывает выбранную строку (первую после открытия папки или поиска).
        /// </summary>
        private void ShowPreviewForSelection()
        {
            PopupItem item = ItemsList.SelectedItem as PopupItem;
            if (item == null)
            {
                HidePreview();
                return;
            }

            ShowPreview(item, GetContainer(item));
        }

        private void SetItemsSource(List<PopupItem> items)
        {
            // Превью держит ссылку на старый элемент списка — убираем его до пересоздания
            HidePreview();

            // Пересоздаём источник, чтобы проставились номера и обновились шаблоны
            ItemsList.ItemsSource = null;
            ItemsList.ItemsSource = items;
        }

        protected override void OnClosed(EventArgs e)
        {
            HidePreview();
            base.OnClosed(e);
        }

        private static void AssignNumbers(List<PopupItem> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                items[i].Number = i + 1;
            }
        }

        private void BuildRoot(List<QuickPhraseNode> rootNodes, List<ClipboardEntry> history)
        {
            if (rootNodes != null)
                AddNodes(rootNodes, _root);

            if (history == null || history.Count == 0)
                return;

            PopupItem historyFolder = new PopupItem { IsFolder = true, Title = "История буфера" };
            for (int i = 0; i < history.Count; i++)
            {
                ClipboardEntry entry = history[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.Text))
                    continue;

                historyFolder.Children.Add(new PopupItem
                {
                    IsFolder = false,
                    Title = entry.Preview,
                    Text = entry.Text
                });
            }

            if (historyFolder.Children.Count > 0)
                _root.Add(historyFolder);
        }

        private static void AddNodes(List<QuickPhraseNode> nodes, List<PopupItem> target)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                QuickPhraseNode node = nodes[i];
                if (node == null)
                    continue;

                PopupItem item = new PopupItem();
                item.IsFolder = node.IsFolder;
                item.Title = node.Title ?? string.Empty;

                if (node.IsFolder)
                {
                    AddNodes(node.Children, item.Children);
                }
                else
                {
                    item.Text = node.Text ?? string.Empty;
                }

                target.Add(item);
            }
        }
    }
}
