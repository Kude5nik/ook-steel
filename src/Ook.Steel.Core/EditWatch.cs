using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Notices that the user changes parts of a connection by hand (Pavel 2026-12-24). After the first change a small panel appears that blocks nothing:
    /// work on, and at the end press its button; then the three choices come (Flow.AskByHand). No question comes while the user works.
    /// </summary>
    public static class EditWatch
    {
        const string Key = "OokSteel.EditWatch";
        /// <summary>One change can touch many elements (a level is moved): not more connections than this are compared at once.</summary>
        const int Most = 25;

        /// <summary>Commands of the plugin that are running: their changes are not the user's.</summary>
        internal static int Busy;

        static ExternalEvent _event; static string _model;
        static readonly List<string> _found = new List<string>(); static readonly HashSet<string> _muted = new HashSet<string>();
        static readonly Dictionary<ElementId, string> _parts = new Dictionary<ElementId, string>(); static bool _stale = true;
        static Window _panel; static TextBlock _text;

        /// <summary>Starts watching, once per Revit session; a newer build of this DLL takes the place of an older one.</summary>
        public static void Ensure(UIApplication ui)
        {
            var dom = AppDomain.CurrentDomain; var ver = typeof(EditWatch).Assembly.ManifestModule.ModuleVersionId.ToString();
            if (dom.GetData(Key) is object[] old)
            {
                if ((old[0] as string) == ver) return;
                try { (old[1] as Action)?.Invoke(); } catch (Exception ex) { Log.Write("Edit watch of the older build: " + ex.Message); }
            }
            var app = ui.Application; _event = ExternalEvent.Create(new Handler());
            ConnectionStore.Watch(true); app.DocumentChanged += Changed; app.DocumentClosing += Closing; ui.ViewActivated += Activated;
            // called later from a command of the newer build, where Revit allows it
            dom.SetData(Key, new object[] { ver, (Action)(() => { ConnectionStore.Watch(false); app.DocumentChanged -= Changed; app.DocumentClosing -= Closing; ui.ViewActivated -= Activated; Close(); }) });
            Log.Write("Edit watch started");
        }

        static void Closing(object s, DocumentClosingEventArgs e) { if (Id(e.Document) == _model) Reset(null); }
        static void Activated(object s, Autodesk.Revit.UI.Events.ViewActivatedEventArgs e) { try { if (_model != null && e.Document != null && Id(e.Document) != _model) Reset(null); } catch { } }
        static string Id(Document doc) => doc.PathName + "|" + doc.Title;

        static void Reset(string model) { _model = model; _found.Clear(); _muted.Clear(); _parts.Clear(); _stale = true; Close(); }

        static void Changed(object sender, DocumentChangedEventArgs e)
        {
            try
            {
                var doc = e.GetDocument(); if (doc.IsFamilyDocument || doc.IsLinked) return;
                ConnectionStore.Forget(doc, e);
                var names = e.GetTransactionNames(); bool step = e.Operation == UndoOperation.TransactionUndone || e.Operation == UndoOperation.TransactionRedone;
                bool own = Busy > 0 || !step && names.Any(n => n.StartsWith("Ook", StringComparison.Ordinal));
                if (Id(doc) != _model) { if (own) return; Reset(Id(doc)); }
                if (own) { _stale = true; return; }   // the plugin's own changes

                var hit = new HashSet<string>();
                var gone = e.GetDeletedElementIds();
                if (gone.Count > 0)
                {
                    // a deleted part is known only from the connections read before
                    if (_stale) Remember(doc);
                    foreach (var id in gone) if (_parts.TryGetValue(id, out var c)) hit.Add(c);
                    hit.UnionWith(_found);   // a copied part may be gone again
                }
                foreach (var id in Touched(doc, e)) if (ConnectionStore.IdOf(doc.GetElement(id)) is string c) hit.Add(c);
                if (step) { _stale = true; hit.UnionWith(_found); }
                if (hit.Count == 0) return;
                bool news = false;
                foreach (var c in hit.Take(Most))
                {
                    var rec = ConnectionStore.Load(doc, c); bool pending = rec != null && HandEdits.Pending(doc, rec);
                    if (!pending) news |= _found.Remove(c);
                    else if (!_found.Contains(c)) { _found.Add(c); news = true; }
                }
                if (news) Show(doc);
            }
            catch (Exception ex) { Log.Write("Edit watch: " + ex); }
        }

        static IEnumerable<ElementId> Touched(Document doc, DocumentChangedEventArgs e) => e.GetModifiedElementIds(ConnectionStore.Filter).Concat(e.GetAddedElementIds(ConnectionStore.Filter));

        /// <summary>Which part belongs to which connection, with the parts that are gone (they are still in the lists of the connections).</summary>
        static void Remember(Document doc)
        {
            _parts.Clear(); _stale = false;
            foreach (var r in ConnectionStore.All(doc)) foreach (var id in ConnectionStore.Split(r.State.S(ConnectionStore.IdsKey))) _parts[id] = r.Id;
        }

        static void Show(Document doc)
        {
            var open = _found.Where(c => !_muted.Contains(c)).ToList(); if (open.Count == 0) { Close(); return; }
            var names = open.Select(c => ConnectionStore.Load(doc, c)).Where(r => r != null).Select(r => r.Params.S(NodeTypes.TypeKey) is string t && t != "" ? t : Registry.Code(r.Kind) ?? "").Distinct().ToList();
            string head = Lang.T("You are changing a node by hand") + ": " + string.Join(", ", names);
            if (_panel == null) Open();
            _text.Text = head;
        }

        static void Open()
        {
            var blue = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1f, 0x6f, 0xc5));
            var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, FontFamily = Look.Font,
                Background = Brushes.White, BorderBrush = blue, BorderThickness = new Thickness(1.5), WindowStartupLocation = WindowStartupLocation.Manual };
            try { if (Look.RevitHwnd != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(w).Owner = Look.RevitHwnd; } catch { }
            var all = new StackPanel { Margin = new Thickness(14, 10, 14, 12), MaxWidth = 380 };
            var top = new DockPanel();
            var x = new Button { Content = "✕", Width = 22, Height = 22, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.Gray, Focusable = false, VerticalAlignment = VerticalAlignment.Top, ToolTip = Lang.T("Hide. The choices come later with Edit Connection.") };
            x.Click += (s, e) => { _muted.UnionWith(_found); Close(); };
            DockPanel.SetDock(x, Dock.Right); top.Children.Add(x);
            _text = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) }; top.Children.Add(_text); all.Children.Add(top);
            all.Children.Add(new TextBlock { Text = Lang.T("Work on, nothing is asked. When everything is ready, press the button: apply the changes to all the same nodes, save them as a new type, or put the node back as it was."), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) });
            var b = new Button { Content = Lang.T("Ready, what to do with the changes"), Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Background = blue, Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Focusable = false };
            b.Click += (s, e) => { var r = _event?.Raise(); if (r != ExternalEventRequest.Accepted) Log.Write("Edit watch button: " + r); };
            all.Children.Add(b); w.Content = all;
            void Place() { var a = SystemParameters.WorkArea; w.Left = a.Right - w.ActualWidth - 24; w.Top = a.Bottom - w.ActualHeight - 48; }
            w.Loaded += (s, e) => Place(); w.SizeChanged += (s, e) => Place();
            w.Closed += (s, e) => { if (_panel == w) _panel = null; };
            _panel = w; w.Show();
        }

        static void Close() { var w = _panel; _panel = null; try { w?.Close(); } catch { } }

        sealed class Handler : IExternalEventHandler
        {
            public string GetName() => "Ook changes by hand";
            public void Execute(UIApplication ui)
            {
                var doc = ui.ActiveUIDocument?.Document; if (doc == null || Id(doc) != _model) return;
                Close(); Busy++;
                try { Flow.FinishByHand(ui, _found.ToList()); }
                catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message)); }
                finally { Busy--; }
                // cancelled: the panel comes back, the changes are still open
                try { _found.RemoveAll(c => !(ConnectionStore.Load(doc, c) is ConnectionRecord r) || !HandEdits.Pending(doc, r)); if (_found.Count > 0) Show(doc); }
                catch (Exception ex) { Log.Write("Edit watch: " + ex.Message); }
            }
        }

        /// <summary>After a command of the plugin: what it has settled leaves the panel.</summary>
        internal static void After(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument?.Document; if (doc == null || _found.Count == 0 || Id(doc) != _model) return;
            _found.RemoveAll(c => !(ConnectionStore.Load(doc, c) is ConnectionRecord r) || !HandEdits.Pending(doc, r));
            if (_found.Count == 0) Close();
        }
    }
}
