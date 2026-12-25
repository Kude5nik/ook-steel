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
    /// work on, and at the end press one of its three buttons (apply to all the same, new type, put back). No question comes while the user works.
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
        static Window _panel; static TextBlock _text, _all; static bool _empty; static Flow.HandChoice _choice;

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

        static void Closing(object s, DocumentClosingEventArgs e) { try { ConnectionStore.Closed(e.Document); NodeViews.Closed(e.Document); if (Id(e.Document) == _model) Reset(null); Geometry.Native.Release(); } catch (Exception ex) { Log.Write("Edit watch: " + ex.Message); } }
        static void Activated(object s, Autodesk.Revit.UI.Events.ViewActivatedEventArgs e) { try { if (_model != null && e.Document != null && Id(e.Document) != _model) Reset(null); } catch { } }
        static string Id(Document doc) => doc.PathName + "|" + doc.Title;

        static void Reset(string model) { _model = model; _found.Clear(); _lost.Clear(); _muted.Clear(); _parts.Clear(); _stale = true; Close(); }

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
                bool news = false; var lost = gone.Count > 0 || step ? Lost(doc) : new HashSet<string>(); if (!lost.SetEquals(_lost)) { _lost.Clear(); _lost.UnionWith(lost); _muted.ExceptWith(lost); news = true; }
                foreach (var c in hit.Take(Most))
                {
                    var rec = ConnectionStore.Load(doc, c); bool pending = lost.Contains(c) || rec != null && HandEdits.Pending(doc, rec);
                    if (!pending) news |= _found.Remove(c);
                    else if (!_found.Contains(c)) { _found.Add(c); news = true; }
                }
                if (news) Show(doc);
            }
            catch (Exception ex) { Log.Write("Edit watch: " + ex); }
            finally { Geometry.Native.Rest(); }
        }

        /// <summary>Connections of which no part is left (Pavel 2026-12-25): the panel stays, the members are still cut for them.</summary>
        static readonly HashSet<string> _lost = new HashSet<string>();
        static HashSet<string> Lost(Document doc) => new HashSet<string>(ConnectionStore.Lost(doc).Select(r => r.Id));
        static bool Open(Document doc, string c) => _lost.Contains(c) || ConnectionStore.Load(doc, c) is ConnectionRecord r && HandEdits.Pending(doc, r);
        /// <summary>What has been settled leaves the list.</summary>
        static void Settled(Document doc) { _lost.Clear(); _lost.UnionWith(Lost(doc)); _found.RemoveAll(c => !Open(doc, c)); }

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
            bool empty = open.Any(_lost.Contains); if (_panel != null && empty != _empty) Close();
            var recs = empty ? ConnectionStore.Lost(doc).Where(r => open.Contains(r.Id)).ToList() : open.Select(c => ConnectionStore.Load(doc, c)).Where(r => r != null).ToList();
            var names = recs.Select(r => r.Params.S(NodeTypes.TypeKey) is string t && t != "" ? t : Registry.Code(r.Kind) ?? "").Distinct().ToList();
            string head = Lang.T(empty ? "All parts of the connection are deleted" : "You are changing a node by hand") + ": " + string.Join(", ", names);
            if (_panel == null) Open(empty);
            _text.Text = head; if (empty) return;
            // how many nodes the first button changes
            var types = open.Select(c => ConnectionStore.Load(doc, c)?.Params.S(NodeTypes.TypeKey)).Where(t => !string.IsNullOrEmpty(t)).Distinct().ToList();
            int same = types.Count == 0 ? 0 : NodeTypes.Nodes(doc).Count(n => types.Contains(n.Type));
            _all.Text = same > 1 ? Lang.T("Apply to all the same") + " (" + same + ")" : Lang.T("Keep the changes in the type");
        }

        static void Open(bool empty)
        {
            _empty = empty;
            var blue = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1f, 0x6f, 0xc5));
            var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, FontFamily = Look.Font,
                Background = Brushes.White, BorderBrush = blue, BorderThickness = new Thickness(1.5), WindowStartupLocation = WindowStartupLocation.Manual };
            try { if (Look.RevitHwnd != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(w).Owner = Look.RevitHwnd; } catch { }
            var all = new StackPanel { Margin = new Thickness(14, 10, 14, 12), MaxWidth = 380 };
            var top = new DockPanel();
            var x = new Button { Content = "✕", Width = 22, Height = 22, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.Gray, Focusable = false, VerticalAlignment = VerticalAlignment.Top, ToolTip = Lang.T("Hide. The choices come later with Edit Node.") };
            x.Click += (s, e) => { _muted.UnionWith(_found); Close(); };
            DockPanel.SetDock(x, Dock.Right); top.Children.Add(x);
            _text = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) }; top.Children.Add(_text); all.Children.Add(top);
            all.Children.Add(new TextBlock { Text = Lang.T(empty ? "The beam and the column are still cut to length for it. What to do?" : "Finish your changes, then choose what to do with them:"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) });
            _all = new TextBlock();
            Button Choice(object content, string tip, Flow.HandChoice what, bool main)
            {
                var b = new Button { Content = content, ToolTip = Lang.T(tip), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left, Background = main ? blue : Brushes.White, Foreground = main ? Brushes.White : blue, BorderBrush = blue, BorderThickness = new Thickness(1), FontWeight = FontWeights.SemiBold, Focusable = false };
                b.Click += (s, e) => { _choice = what; var r = _event?.Raise(); if (r != ExternalEventRequest.Accepted) Log.Write("Edit watch button: " + r); };
                all.Children.Add(b); return b;
            }
            if (empty)
            {
                Choice(Lang.T("Delete the connection here"), "The beam and the column get their length back. Other nodes of this type are not changed.", Flow.HandChoice.All, true);
                Choice(Lang.T("Put it back as it was"), "The changes made by hand are removed.", Flow.HandChoice.Back, false);
            }
            else
            {
                Choice(_all, "The same corrections are made in the other nodes of this type.", Flow.HandChoice.All, true);
                Choice(Lang.T("Save as a new type"), "Only this node has the changes. The type can be placed at other columns and beams of the same sections and angles.", Flow.HandChoice.New, false);
                Choice(Lang.T("Put it back as it was"), "The changes made by hand are removed.", Flow.HandChoice.Back, false);
                all.Children.Add(new TextBlock { Text = Lang.T("The plugin does not check sizes that were changed by hand: look at bolts, edges and welds yourself."), FontSize = 11.5, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });
            }
            w.Content = all;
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
                try { Flow.FinishByHand(ui, _found.ToList(), _choice); }
                catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message)); }
                finally { Busy--; Geometry.Native.Release(); }
                // cancelled: the panel comes back, the changes are still open
                try { Settled(doc); if (_found.Count > 0) Show(doc); }
                catch (Exception ex) { Log.Write("Edit watch: " + ex.Message); }
            }
        }

        /// <summary>After a command of the plugin: what it has settled leaves the panel.</summary>
        internal static void After(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument?.Document; if (doc == null || _found.Count == 0 || Id(doc) != _model) return;
            Settled(doc);
            if (_found.Count == 0) Close();
        }
    }
}
