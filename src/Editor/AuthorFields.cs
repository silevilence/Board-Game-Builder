using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace BoardGame.Editor;

internal static class AuthorFields
{
    public static Control FilePicker(TextBox input, string label, EditorPluginScope scope, params string[] patterns)
    {
        var browse = new Button { Content = "浏览…" };
        browse.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(input) is not {} window) return;
            var selected = await window.StorageProvider.OpenFilePickerAsync(new() {
                Title = label, FileTypeFilter = [new FilePickerFileType(label) { Patterns = patterns }] });
            if (!scope.Cancellation.IsCancellationRequested && selected.FirstOrDefault()?.TryGetLocalPath() is {} path)
                input.Text = path;
        };
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        row.Children.Add(input); Grid.SetColumn(browse, 1); row.Children.Add(browse);
        return row;
    }

    public static void BindAvailability(EditorPluginScope scope, Button button, EditorCommands commands, string id)
    {
        void Refresh() => button.IsEnabled = commands.CanExecute(id);
        commands.Changed += Refresh;
        scope.Own(new Cleanup(() => commands.Changed -= Refresh));
        Refresh();
    }
}
