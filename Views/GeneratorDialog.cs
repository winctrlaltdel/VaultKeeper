using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VaultKeeper.Helpers;

namespace VaultKeeper.Views;

/// <summary>Password and passphrase generator.</summary>
public static class GeneratorDialog
{
    private sealed record Separator(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    public static async Task<string?> ShowAsync(XamlRoot root)
    {
        var mode = new RadioButtons { Header = "Type", SelectedIndex = 0 };
        mode.Items.Add("Random password");
        mode.Items.Add(PasswordGenerator.Words.Count > 0 ? "Passphrase (words)" : "Passphrase (word list missing)");

        // Random password options
        var length = new Slider { Header = "Length", Minimum = 8, Maximum = 64, Value = 20, StepFrequency = 1 };
        var lower = new CheckBox { Content = "a–z", IsChecked = true };
        var upper = new CheckBox { Content = "A–Z", IsChecked = true };
        var digits = new CheckBox { Content = "0–9", IsChecked = true };
        var symbols = new CheckBox { Content = "Symbols (!@#…)", IsChecked = true };
        var ambiguous = new CheckBox { Content = "Avoid look-alike characters (I, l, 1, O, 0…)", IsChecked = false };
        var sets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        sets.Children.Add(lower); sets.Children.Add(upper); sets.Children.Add(digits); sets.Children.Add(symbols);
        var randomPanel = new StackPanel { Spacing = 8 };
        randomPanel.Children.Add(length);
        randomPanel.Children.Add(sets);
        randomPanel.Children.Add(ambiguous);

        // Passphrase options
        var words = new Slider { Header = "Words", Minimum = 3, Maximum = 10, Value = 5, StepFrequency = 1 };
        var separators = new List<Separator> { new("-", "Hyphen  (-)"), new(" ", "Space"), new(".", "Period  (.)"), new("_", "Underscore  (_)"), new("", "None") };
        var separator = new ComboBox { Header = "Separator", ItemsSource = separators, SelectedIndex = 0 };
        var capitalize = new CheckBox { Content = "Capitalize words", IsChecked = true };
        var number = new CheckBox { Content = "Add a number", IsChecked = true };
        var passphrasePanel = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        passphrasePanel.Children.Add(words);
        passphrasePanel.Children.Add(separator);
        passphrasePanel.Children.Add(capitalize);
        passphrasePanel.Children.Add(number);

        var preview = new TextBox
        {
            Header = "Generated",
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
        };
        var strength = new TextBlock { Opacity = 0.75, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
        var again = new Button { Content = "Generate again" };

        void Generate()
        {
            bool passphrase = mode.SelectedIndex == 1 && PasswordGenerator.Words.Count > 0;
            randomPanel.Visibility = passphrase ? Visibility.Collapsed : Visibility.Visible;
            passphrasePanel.Visibility = passphrase ? Visibility.Visible : Visibility.Collapsed;
            double bits;
            if (passphrase)
            {
                int n = (int)words.Value;
                preview.Text = PasswordGenerator.GeneratePassphrase(n, (separator.SelectedItem as Separator)?.Value ?? "-",
                    capitalize.IsChecked == true, number.IsChecked == true);
                bits = PasswordGenerator.PassphraseEntropyBits(n, number.IsChecked == true);
            }
            else
            {
                int n = (int)length.Value;
                preview.Text = PasswordGenerator.Generate(n, lower.IsChecked == true, upper.IsChecked == true,
                    digits.IsChecked == true, symbols.IsChecked == true, ambiguous.IsChecked == true);
                bits = PasswordGenerator.RandomEntropyBits(n, lower.IsChecked == true, upper.IsChecked == true,
                    digits.IsChecked == true, symbols.IsChecked == true);
            }
            string rating = bits >= 100 ? "Excellent" : bits >= 75 ? "Strong" : bits >= 60 ? "Good" : bits >= 45 ? "Fair" : "Weak";
            strength.Text = $"Strength: {rating}  (about {bits:0} bits)";
        }

        mode.SelectionChanged += (_, _) => Generate();
        length.ValueChanged += (_, _) => Generate();
        words.ValueChanged += (_, _) => Generate();
        separator.SelectionChanged += (_, _) => Generate();
        foreach (var box in new[] { lower, upper, digits, symbols, ambiguous, capitalize, number })
        {
            box.Checked += (_, _) => Generate();
            box.Unchecked += (_, _) => Generate();
        }
        again.Click += (_, _) => Generate();

        var panel = new StackPanel { Spacing = 12, MinWidth = 440 };
        panel.Children.Add(mode);
        panel.Children.Add(randomPanel);
        panel.Children.Add(passphrasePanel);
        panel.Children.Add(preview);
        panel.Children.Add(strength);
        panel.Children.Add(again);
        Generate();

        var dialog = new ContentDialog
        {
            Title = "Password generator",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = "Use this password",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? preview.Text : null;
    }
}
