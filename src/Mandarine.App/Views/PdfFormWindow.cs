using System.Windows;
using System.Windows.Controls;
using Mandarine.App.Services;
using Mandarine.Core;
using Mandarine.Core.Converters;

namespace Mandarine.App.Views;

/// <summary>Fill in the fields of a PDF form; the result is a copy next to the original.</summary>
internal sealed class PdfFormWindow : Window
{
    private readonly string _path;
    private readonly List<(PdfFormField Field, Func<string> Read)> _inputs = [];

    public PdfFormWindow(string path)
    {
        _path = path;
        IReadOnlyList<PdfFormField> fields;
        try
        {
            fields = PdfForms.Read(path);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(ErrorText.For(ex), ex);
        }

        if (fields.Count == 0)
        {
            throw new InvalidOperationException("Ce PDF n'a pas de champs à remplir. Pour écrire sur un PDF ordinaire, utilisez « Modifier le texte ».");
        }

        Title = $"Remplir le formulaire – {System.IO.Path.GetFileName(path)}";
        DialogStyle.Frameless(this, 640);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var rows = new StackPanel();
        foreach (var field in fields)
        {
            var label = DialogStyle.Muted(field.Name, 12.5);
            label.Margin = new Thickness(2, 10, 0, 4);
            rows.Children.Add(label);
            rows.Children.Add(Editor(field));
        }

        var scroll = new ScrollViewer { Content = rows, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var cancel = DialogStyle.Button("Annuler", primary: false, isCancel: true);
        var save = DialogStyle.Button("Enregistrer une copie", primary: true, isDefault: true);
        cancel.Click += (_, _) => Close();
        save.Click += (_, _) => Save();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { cancel, save } };
        var note = DialogStyle.Muted($"{fields.Count} champ{(fields.Count > 1 ? "s" : string.Empty)}. L'original n'est pas modifié : « … - rempli.pdf » est créé à côté.", 12);
        note.Margin = new Thickness(0, 12, 0, 0);

        var card = DialogStyle.Card(new StackPanel
        {
            Children = { DialogStyle.Header("", System.IO.Path.GetFileName(path), "Remplir le formulaire", Close), scroll, note, buttons },
        });
        Content = card;
        DialogStyle.Appear(this, card);
    }

    private FrameworkElement Editor(PdfFormField field)
    {
        switch (field.Kind)
        {
            case PdfFieldKind.CheckBox:
                var box = new CheckBox { IsChecked = field.Value == "true", Content = new TextBlock { Text = "Coché", FontSize = 13.5 } };
                box.SetResourceReference(Control.ForegroundProperty, "Text.Primary");
                System.Windows.Automation.AutomationProperties.SetName(box, field.Name);
                _inputs.Add((field, () => box.IsChecked == true ? "true" : "false"));
                return box;

            case PdfFieldKind.Choice when field.Options.Count > 0:
                var choice = new ComboBox { ItemsSource = field.Options, SelectedItem = field.Value, Height = 36 };
                System.Windows.Automation.AutomationProperties.SetName(choice, field.Name);
                _inputs.Add((field, () => choice.SelectedItem as string ?? field.Value));
                return choice;

            default:
                var text = new TextBox { Text = field.Value };
                DialogStyle.StyleField(text, 36);
                System.Windows.Automation.AutomationProperties.SetName(text, field.Name);
                _inputs.Add((field, () => text.Text));
                // Date of the day, in one click: the most common thing to put in a form.
                var date = DialogStyle.Button("Date du jour", primary: false);
                date.Margin = new Thickness(8, 0, 0, 0);
                date.Click += (_, _) => text.Text = DateTime.Now.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
                var line = new DockPanel();
                DockPanel.SetDock(date, Dock.Right);
                line.Children.Add(date);
                line.Children.Add(text);
                return line;
        }
    }

    private void Save()
    {
        var output = OutputPaths.ForFile(_path, "pdf", null, "rempli");
        try
        {
            PdfForms.Fill(_path, output, _inputs.ToDictionary(i => i.Field.Name, i => i.Read()));
        }
        catch (Exception ex)
        {
            OutputPaths.Discard(output);
            ErrorLog.Write(ex);
            MessageBox.Show(this, ErrorText.For(ex), "Mandarine", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        TrayBridge.Notify("Formulaire rempli", $"{System.IO.Path.GetFileName(_path)} → {System.IO.Path.GetFileName(output)}", output);
        Close();
    }
}
