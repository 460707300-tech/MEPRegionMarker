using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MEPRegionMarker
{
    public partial class ParameterInputWindow : Window
    {
        public string SelectedParameterName { get; private set; }
        public string ParameterValue { get; private set; }

        public ParameterInputWindow(List<string> parameterNames)
        {
            Title = "选择参数";
            Width = 400;
            SizeToContent = System.Windows.SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;

            var grid = new Grid();
            grid.Margin = new Thickness(15);

            for (int i = 0; i < 5; i++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            grid.Children.Add(new Label
            {
                Content = "选择项目参数：",
                Margin = new Thickness(0, 0, 0, 3)
            });
            Grid.SetRow(grid.Children[grid.Children.Count - 1], 0);

            var comboBox = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
            // 包含"无关"的参数置顶
            var sorted = new List<string>(parameterNames);
            int topIdx = sorted.FindIndex(n => n.Contains("无关"));
            if (topIdx > 0)
            {
                var top = sorted[topIdx];
                sorted.RemoveAt(topIdx);
                sorted.Insert(0, top);
            }
            foreach (var name in sorted)
                comboBox.Items.Add(name);
            if (comboBox.Items.Count > 0)
                comboBox.SelectedIndex = 0;
            Grid.SetRow(comboBox, 1);
            grid.Children.Add(comboBox);

            grid.Children.Add(new Label
            {
                Content = "参数值（输入要填写的文字）：",
                Margin = new Thickness(0, 0, 0, 3)
            });
            Grid.SetRow(grid.Children[grid.Children.Count - 1], 2);

            var textBox = new TextBox
            {
                Text = "无关管线",
                Margin = new Thickness(0, 0, 0, 15)
            };
            Grid.SetRow(textBox, 3);
            grid.Children.Add(textBox);

            var btnPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var okBtn = new Button { Content = "确定", Width = 75, Margin = new Thickness(0, 0, 10, 0) };
            okBtn.Click += (s, e) =>
            {
                SelectedParameterName = comboBox.SelectedItem as string;
                ParameterValue = textBox.Text;
                DialogResult = true;
                Close();
            };
            btnPanel.Children.Add(okBtn);

            var cancelBtn = new Button { Content = "取消", Width = 75 };
            cancelBtn.Click += (s, e) =>
            {
                DialogResult = false;
                Close();
            };
            btnPanel.Children.Add(cancelBtn);

            Grid.SetRow(btnPanel, 4);
            grid.Children.Add(btnPanel);

            Content = grid;
        }
    }

    public partial class ProgressWindow : Window
    {
        private ProgressBar _bar;
        private TextBlock _label;
        private TextBlock _timerLabel;
        private DateTime _startTime;
        public bool Cancelled { get; private set; }

        public ProgressWindow(int total)
        {
            Title = "正在标记...";
            Width = 450;
            SizeToContent = System.Windows.SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            _startTime = DateTime.Now;

            var grid = new Grid();
            grid.Margin = new Thickness(15);

            for (int i = 0; i < 4; i++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _label = new TextBlock
            {
                Text = $"正在处理 0 / {total}",
                Margin = new Thickness(0, 0, 0, 3)
            };
            Grid.SetRow(_label, 0);
            grid.Children.Add(_label);

            _timerLabel = new TextBlock
            {
                Text = "用时: 00:00",
                Margin = new Thickness(0, 0, 0, 5),
                Foreground = System.Windows.Media.Brushes.Gray
            };
            Grid.SetRow(_timerLabel, 1);
            grid.Children.Add(_timerLabel);

            _bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Height = 25,
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(_bar, 2);
            grid.Children.Add(_bar);

            var cancelBtn = new Button
            {
                Content = "取消",
                Width = 75,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            cancelBtn.Click += (s, e) =>
            {
                Cancelled = true;
                Close();
            };
            Grid.SetRow(cancelBtn, 3);
            grid.Children.Add(cancelBtn);

            Content = grid;
        }

        public void UpdateProgress(int current, int total)
        {
            Dispatcher.Invoke(() =>
            {
                _bar.Value = (double)current / total * 100.0;
                _label.Text = $"正在处理 {current} / {total}";
                var elapsed = DateTime.Now - _startTime;
                _timerLabel.Text = $"用时: {elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
            }, System.Windows.Threading.DispatcherPriority.Render);
        }
    }
}
