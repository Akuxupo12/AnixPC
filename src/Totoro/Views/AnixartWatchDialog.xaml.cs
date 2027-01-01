using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml.Controls;
using Totoro.ViewModels;

namespace Totoro.Views;

public sealed partial class AnixartWatchDialog : UserControl
{
    public AnixartWatchDialog()
    {
        InitializeComponent();
    }

    [GeneratedDependencyProperty]
    public partial AnixartWatchDialogViewModel? ViewModel { get; set; }
}