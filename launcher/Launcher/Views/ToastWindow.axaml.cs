using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

namespace Jukebox.Launcher.Views;

public partial class ToastWindow : Window
{
    public ToastWindow()
    {
        AvaloniaXamlLoader.Load(this);
        PointerPressed += OnPointerPressed;
    }

    public void SetMessage(string title, string message)
    {
        this.FindControl<TextBlock>("TitleText")?.SetValue(TextBlock.TextProperty, title);
        this.FindControl<TextBlock>("MessageText")?.SetValue(TextBlock.TextProperty, message);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs eventArguments) => Close();
}
