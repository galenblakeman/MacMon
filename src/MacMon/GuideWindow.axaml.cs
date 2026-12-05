using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MacMon;

public sealed partial class GuideWindow : Window
{
    public GuideDestination? Destination { get; private set; }
    public GuideWindow()
    {
        InitializeComponent();
        GuideTopics.ItemsSource = FeatureGuide.Topics;
        CancelAction.Click += (_, _) => Close();
    }
    private void OnShowGuide(object? sender, RoutedEventArgs args)
    {
        if (sender is not Control { DataContext: GuideTopic topic }) return;
        Destination = topic.Destination; Close();
    }
}
