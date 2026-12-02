using System.Windows;
using Pepipunto.Services;

namespace Pepipunto.UI
{
    /// <summary>
    /// Диалог создания и редактирования фразы или папки.
    /// Для фразы название по умолчанию берётся из первых слов текста.
    /// </summary>
    public partial class QuickPhraseEditorWindow : Window
    {
        private readonly bool _isFolder;
        private bool _updatingTitle;
        private bool _titleTouched;

        public string ResultTitle { get; private set; }

        public string ResultText { get; private set; }

        public QuickPhraseEditorWindow(bool isFolder, string title, string text)
        {
            InitializeComponent();

            _isFolder = isFolder;
            ResultTitle = title ?? string.Empty;
            ResultText = text ?? string.Empty;

            TitleBox.Text = ResultTitle;
            PhraseBox.Text = ResultText;

            if (isFolder)
            {
                Title = "Папка";
                TextLabel.Visibility = Visibility.Collapsed;
                PhraseBox.Visibility = Visibility.Collapsed;
                HintText.Text = "Название папки. Фразы потом добавляются внутрь.";
                Height = 200;
                MinHeight = 200;
            }
            else
            {
                Title = "Фраза";
                if (!string.IsNullOrEmpty(ResultTitle))
                {
                    _titleTouched = true;
                }
            }

            Loaded += (s, e) =>
            {
                if (string.IsNullOrEmpty(TitleBox.Text))
                {
                    TitleBox.Focus();
                }
                else
                {
                    PhraseBox.Focus();
                    PhraseBox.CaretIndex = PhraseBox.Text.Length;
                }
            };
        }

        private void TitleBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_updatingTitle)
                return;

            _titleTouched = true;
        }

        private void PhraseBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_isFolder || _titleTouched)
                return;

            _updatingTitle = true;
            TitleBox.Text = QuickDataService.MakePreview(PhraseBox.Text);
            _updatingTitle = false;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            string title = (TitleBox.Text ?? string.Empty).Trim();
            string text = _isFolder ? ResultText : (PhraseBox.Text ?? string.Empty);

            if (_isFolder && title.Length == 0)
            {
                MessageBox.Show("Укажите название папки.", "Pepipunto", MessageBoxButton.OK, MessageBoxImage.Information);
                TitleBox.Focus();
                return;
            }

            if (!_isFolder && text.Trim().Length == 0)
            {
                MessageBox.Show("Введите текст фразы.", "Pepipunto", MessageBoxButton.OK, MessageBoxImage.Information);
                PhraseBox.Focus();
                return;
            }

            if (title.Length == 0)
                title = QuickDataService.MakePreview(text);

            ResultTitle = title;
            ResultText = text;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
