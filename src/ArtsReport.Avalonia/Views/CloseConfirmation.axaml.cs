using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ArtsReport.Desktop.Runtime.Designer;
namespace ArtsReport.Avalonia.Views;
internal partial class CloseConfirmation:Window
{
    public CloseConfirmation()=>AvaloniaXamlLoader.Load(this);
    private void Save(object? sender,RoutedEventArgs e)=>Close(CloseChoice.Save);
    private void Discard(object? sender,RoutedEventArgs e)=>Close(CloseChoice.Discard);
    private void Cancel(object? sender,RoutedEventArgs e)=>Close(CloseChoice.Cancel);
}
