using Avalonia.Controls;
using Avalonia.Layout;
using VaultKeeper.Helpers;

namespace VaultKeeper.Linux.Views;

/// <summary>Password and passphrase generator.</summary>
public static class GeneratorDialog
{
    private sealed record Separator(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    public static async Task<string?> ShowAsync(Window owner)
    {
        var random = new RadioButton { Content = "Random password", GroupName = "gen", IsChecked = true };
        var phrase = new RadioButton
        {
            Content = PasswordGenerator.Words.Count > 0 ? "Passphrase (words)" : "Passphrase (word list missing)",
            GroupName = "gen",
            IsEnabled = PasswordGenerator.Words.Count > 0,
        };

        var lengthLabel = Ui.Text("Length: 20", 13, opacity: 0.85);
        var length = new Slider { Minimum = 8, Maximum = 64, Value = 20, TickFrequency = 1, IsSnapToTickEnabled = true };
        var lower = new CheckBox { Content = "a–z", IsChecked = true };
        var upper = new CheckBox { Content = "A–Z", IsChecked = true };
        var digits = new CheckBox { Content = "0–9", IsChecked = true };
        var symbols = new CheckBox { Content = "Symbols (!@#…)", IsChecked = true };
        var ambiguous = new CheckBox { Content = "Avoid look-alike characters (I, l, 1, O, 0…)" };
        var randomPanel = Ui.Stack(8, lengthLabel, length, Ui.Row(12, lower, upper, digits, symbols), ambiguous);

        var wordsLabel = Ui.Text("Words: 5", 13, opacity: 0.85);
        var words = new Slider { Minimum = 3, Maximum = 10, Value = 5, TickFrequency = 1, IsSnapToTickEnabled = true };
        var separators = new List<Separator> { new("-", "Hyphen  (-)"), new(" ", "Space"), new(".", "Period  (.)"), new("_", "Underscore  (_)"), new("", "None") };
        var separator = new ComboBox { ItemsSource = separators, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var capitalize = new CheckBox { Content = "Capitalize words", IsChecked = true };
        var number = new CheckBox { Content = "Add a number", IsChecked = true };
        var phrasePanel = Ui.Stack(8, wordsLabel, words, Ui.Labeled("Separator", separator), capitalize, number);
        phrasePanel.IsVisible = false;

        var preview = new TextBox { IsReadOnly = true, FontFamily = Ui.Mono, FontSize = 16, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var strength = Ui.Muted("");

        void Generate()
        {
            bool passphrase = phrase.IsChecked == true && PasswordGenerator.Words.Count > 0;
            randomPanel.IsVisible = !passphrase;
            phrasePanel.IsVisible = passphrase;
            double bits;
            if (passphrase)
            {
                int n = (int)words.Value;
                wordsLabel.Text = $"Words: {n}";
                preview.Text = PasswordGenerator.GeneratePassphrase(n, (separator.SelectedItem as Separator)?.Value ?? "-",
                    capitalize.IsChecked == true, number.IsChecked == true);
                bits = PasswordGenerator.PassphraseEntropyBits(n, number.IsChecked == true);
            }
            else
            {
                int n = (int)length.Value;
                lengthLabel.Text = $"Length: {n}";
                preview.Text = PasswordGenerator.Generate(n, lower.IsChecked == true, upper.IsChecked == true,
                    digits.IsChecked == true, symbols.IsChecked == true, ambiguous.IsChecked == true);
                bits = PasswordGenerator.RandomEntropyBits(n, lower.IsChecked == true, upper.IsChecked == true,
                    digits.IsChecked == true, symbols.IsChecked == true);
            }
            string rating = bits >= 100 ? "Excellent" : bits >= 75 ? "Strong" : bits >= 60 ? "Good" : bits >= 45 ? "Fair" : "Weak";
            strength.Text = $"Strength: {rating}  (about {bits:0} bits)";
        }

        random.IsCheckedChanged += (_, _) => Generate();
        length.ValueChanged += (_, _) => Generate();
        words.ValueChanged += (_, _) => Generate();
        separator.SelectionChanged += (_, _) => Generate();
        foreach (var box in new[] { lower, upper, digits, symbols, ambiguous, capitalize, number })
            box.IsCheckedChanged += (_, _) => Generate();
        Generate();

        var panel = Ui.Stack(12,
            Ui.Row(16, random, phrase),
            randomPanel,
            phrasePanel,
            Ui.Labeled("Generated", preview),
            strength,
            Ui.Button("Generate again", Generate));
        var dialog = new Dialog("Password generator", panel, primary: "Use this password", width: 500);
        return await dialog.ShowAsync(owner) == DialogResult.Primary ? preview.Text : null;
    }
}
