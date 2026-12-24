using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ook.Steel.Core.UI
{
    /// <summary>Small window over Revit during long work (self test, many connections): progress and a Stop button. Revit's own thread is busy
    /// (ribbon buttons do not react), so the window runs on a thread of its own and never touches the Revit API.</summary>
    public sealed class ProgressWindow : IDisposable
    {
        volatile bool _stop;
        volatile bool _closing;
        Dispatcher _ui; Window _win; ProgressBar _bar; TextBlock _text;
        public bool StopRequested => _stop;

        public ProgressWindow(int total, string caption, bool canStop = true)
        {
            // texts are read on Revit's thread: the language table belongs to it
            string title = Lang.T(caption), stop = Lang.T("Stop now"), stopping = Lang.T("Stopping after the current connection…");
            using (var ready = new ManualResetEventSlim())
            {
                var th = new Thread(() =>
                {
                    try
                    {
                        _text = new TextBlock { Margin = new Thickness(0, 0, 0, 6) };
                        _bar = new ProgressBar { Height = 14, Maximum = Math.Max(1, total) };
                        var b = new Button { Content = stop, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
                        void Ask() { _stop = true; b.IsEnabled = false; b.Content = stopping; }
                        b.Click += (s, e) => Ask();
                        var sp = new StackPanel { Margin = new Thickness(12) };
                        sp.Children.Add(_text); sp.Children.Add(_bar); if (canStop) sp.Children.Add(b);
                        _win = new Window { Title = title, Content = sp, Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Topmost = true,
                            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, FontFamily = new System.Windows.Media.FontFamily("Segoe UI") };
                        _win.Left = SystemParameters.WorkArea.Right - 400; _win.Top = SystemParameters.WorkArea.Top + 20;
                        // closing the window by its cross also means Stop; it stays until the work has really ended
                        _win.Closing += (s, e) => { if (!_closing) { e.Cancel = true; if (canStop) Ask(); } };
                        _win.Show();
                        // an error in this small window must never close Revit
                        Dispatcher.CurrentDispatcher.UnhandledException += (s, e) => { e.Handled = true; Log.Write("Progress window: " + e.Exception.Message); };
                        _ui = Dispatcher.CurrentDispatcher;
                    }
                    catch (Exception ex) { Log.Write("Test progress window: " + ex.Message); }
                    finally { ready.Set(); }
                    if (_ui != null) Dispatcher.Run();
                }) { IsBackground = true, Name = "Ook progress" };
                th.SetApartmentState(ApartmentState.STA);
                th.Start();
                ready.Wait(TimeSpan.FromSeconds(10));
            }
        }

        public void Report(int done, string text) =>
            _ui?.BeginInvoke(new Action(() => { _bar.Value = done; _text.Text = text; }));

        public void Dispose()
        {
            _closing = true;
            _ui?.BeginInvoke(new Action(() => { try { _win.Close(); } finally { _ui.InvokeShutdown(); } }));
        }
    }
}
