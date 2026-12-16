using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace DynamicIsland;

public partial class ActivitiesView : UserControl
{
    public event Action? Changed, Back;

    public ActivitiesView() => InitializeComponent();

    internal void Refresh(LiveTask[] tasks)
    {
        EnabledSwitch.Set(Settings.Activities, IsVisible);
        // Keep the moving arrows in place while sizes and percentages change.
        var rows = Tasks.Children;
        if (rows.Count > tasks.Length) rows.RemoveRange(tasks.Length, rows.Count - tasks.Length);
        for (int i = 0; i < tasks.Length; i++)
        {
            if (i == rows.Count) rows.Add(new ContentPresenter { ContentTemplate = (DataTemplate)Resources["TaskRow"] });
            ((ContentPresenter)rows[i]).Content = tasks[i];
        }
        Height = 96 + Math.Max(68, 54 * Math.Min(tasks.Length, 5));
        Hint.SetVisible(tasks.Length == 0);
        AutomationProperties.SetName(this, "Текущие операции");
        Hint.Text = !Settings.Activities ? "Показывает окна файловых операций и незавершённые файлы в папке «Загрузки». Проверка локальная и работает только на этой панели."
            : Settings.GameMode ? "Отслеживание приостановлено в игровом режиме."
            : "Пока нет операций. Прогресс проверяется только пока открыта эта панель.";
    }

    void Enable_Click(object sender, RoutedEventArgs e)
    {
        Settings.Activities = !Settings.Activities;
        Changed?.Invoke();
    }

    void Back_Click(object sender, RoutedEventArgs e) => Back?.Invoke();
}
