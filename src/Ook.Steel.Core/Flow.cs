using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>Any member, not the parts of connections. A member of the wrong role can be clicked too: the notice "not ready yet" answers,
    /// before nothing at all happened (Pavel 2026-12-25).</summary>
    class MemberFilter : ISelectionFilter
    {
        readonly HashSet<long> _parts;
        public MemberFilter(HashSet<long> parts) { _parts = parts; }
        public bool AllowElement(Element e) => Pairs.IsMember(e) && !_parts.Contains(Ids.Value(e.Id));
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    /// <summary>Shows the members of the connection as selected in the view while the plugin windows are open.
    /// Cancelled or failed: the user's own selection comes back; after a build (Clear) nothing stays selected.</summary>
    public sealed class Highlight : IDisposable
    {
        readonly UIDocument _ui;
        readonly List<ElementId> _before;
        bool _set, _clear;
        public Highlight(UIDocument ui) { _ui = ui; _before = ui.Selection.GetElementIds().ToList(); }
        public void Show(IEnumerable<Element> members)
        {
            _set = true;
            Apply(members.Where(e => e != null).Select(e => e.Id).Distinct().ToList());
        }
        public void Show(IConnectionType type, object ctx, IEnumerable<Element> members) =>
            Show(type is IAllMembers a ? a.AllMembers(ctx) : members);
        /// <summary>The windows are closed and the connection is going to be built: drop the highlight.</summary>
        public void Clear() { _clear = true; Apply(new List<ElementId>()); }
        void Apply(List<ElementId> ids)
        {
            // only a visual aid: it must never stop the command
            try { _ui.Selection.SetElementIds(ids); _ui.RefreshActiveView(); }
            catch (Exception ex) { Log.Write("Highlight: " + ex.Message); }
        }
        public void Dispose()
        {
            if (_set && !_clear) Apply(_before.Where(id => _ui.Document.GetElement(id) != null).ToList());
        }
    }

    /// <summary>Shared create / edit workflow used by every connection plugin.</summary>
    public static partial class Flow
    {
        public static readonly List<string> Warnings = new List<string>();
        public static bool Quiet;
        /// <summary>Set while many connections are rebuilt at once: no dialog or weld symbols per connection, notes go to BatchNotes.</summary>
        public static bool Batch;
        public static readonly List<string> BatchNotes = new List<string>();
        /// <summary>Raised after a connection is built or rebuilt, inside its undo group (e.g. section colours). Not raised in self test.</summary>
        public static event Action<Document, ConnectionRecord> AfterBuild;
        /// <summary>After one connection: a short note that closes by itself, or (with notes) an information window. Ctrl+Z is named
        /// because students often do not know that the whole connection is one undo step.</summary>
        static void ShowWarnings(IConnectionType type, bool rebuilt, string node = "")
        {
            if (Batch) { BatchNotes.AddRange(Warnings); BatchNotes.AddRange(Neighbours.LastAdvice); }
            else if (!Quiet && Neighbours.LastOverlaps.Count > 0) _overlapNotes = Warnings.ToList(); // Finish asks what to do
            else if (!Quiet)
            {
                var head = (node != "" ? node + " · " : Registry.Code(type.Kind) is string code ? code + " · " : "") + Lang.T(type.Title) + ": " + Lang.T(rebuilt ? "connection rebuilt" : "connection created");
                var undo = Lang.T("Undo: Ctrl+Z");
                if (Warnings.Count > 0) Msg.Info(head + "\n\n" + Lang.T("Notes") + ":\n" + Lang.T(string.Join("\n", Warnings.Distinct())) + "\n\n" + undo);
                else Msg.Toast(head + ". " + undo);
            }
            if (!Quiet) Warnings.Clear(); // the self test (Quiet) reads them after each build
        }
        static List<string> _overlapNotes = new List<string>();

        /// <summary>After one connection: if it overlaps a neighbouring one, says what is wrong and what to do (Pavel 2026-12-23), and does
        /// what the user picks: another type, no connection, or it stays with a red status.</summary>
        static Result Finish(Document doc, ConnectionRecord rec, IList<Element> members, bool rebuilt, Highlight mark)
        {
            if (rec == null || Quiet || Neighbours.LastOverlaps.Count == 0) return Result.Succeeded;
            var answer = Neighbours.Ask(Neighbours.LastOverlaps, Neighbours.LastAdvice, _overlapNotes, rebuilt);
            var own = rec.Members.Select(doc.GetElement).ToList();
            // the connection is already built and is undone with Ctrl+Z: cancelling the next window leaves it as it is
            if (answer == Neighbours.Answer.Another) Replace(doc, rec, own, new List<ConnectionRecord>(), mark);
            else if (answer == Neighbours.Answer.Remove) Remove(doc, Registry.Types[rec.Kind], rec);
            return Result.Succeeded;
        }

        /// <summary>Deletes a connection: the members go back to their state before it; neighbours that used its stiffeners get their own.</summary>
        static void Remove(Document doc, IConnectionType type, ConnectionRecord rec)
        {
            using (var tg = new TransactionGroup(doc, "Ook: delete connection"))
            {
                tg.Start();
                List<string> failed;
                using (NodeTypes.Hold(doc, fresh: true))
                {
                    using (var t = new Transaction(doc, "Ook: delete connection")) { Begin(t); type.Restore(doc, rec); DeleteParts(doc, rec); Commit(t); }
                    NodeTypes.Touch(doc, rec);   // what is left of the node is another type
                    failed = Neighbours.Refresh(doc);
                }
                RefreshWelds(doc);
                tg.Assimilate();
                Warnings.Clear();
                if (failed.Count > 0 && !Quiet) Msg.Info(Lang.T(string.Join("\n", failed)));
            }
        }

        /// <summary>Members first (pre-selection or picking), then only the subtypes that fit them are offered
        /// (the others are greyed out with the reason), then the dimensions window.</summary>
        /// <param name="finder">Finds member sets in a box selection (mass placement); null = one connection at a time.</param>
        public static Result Create(UIApplication uiapp, string title, IEnumerable<IConnectionType> types,
            Func<Document, IList<Element>, List<IList<Element>>> finder = null)
        {
            var uidoc = uiapp.ActiveUIDocument; var doc = uidoc.Document;
            var mark = new Highlight(uidoc);
            try
            {
                Adopt.All(doc);
                var list = types.ToList();
                var prompts = list[0].MemberPrompts;
                var members = new List<Element>(); bool asked = false;
                var pre = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(e => e != null).ToList();
                if (finder != null && pre.Count > prompts.Count)
                {
                    var sets = finder(doc, pre);
                    var connected = Pairs.Connected(doc);
                    var fresh = sets.Where(m => !connected.Contains(Pairs.Key(m[0].Id, m[1].Id))).ToList();
                    if (sets.Count == 0 && Pairs.Close(doc, pre)) throw new NotReadyException();
                    if (sets.Count == 0) throw new OokException("No column and beam that meet were found in the selection. Select a column and a beam that ends at it (a gap of up to 250 mm is fine). A vertical beam counts as a column.");
                    if (fresh.Count == 0 && AskAgain(doc, title, list, sets, mark) is Result again) return again;
                    if (fresh.Count == 0) throw new OokException("Every place in the selection already has a connection. To change one, use Edit Node.");
                    if (AskPlace(doc, title, list, fresh, mark) is Result placed) return placed;
                    if (fresh.Count > 1 && fresh.Count <= 6 && fresh.All(m => m[0].Id == fresh[0][0].Id)) return CreateEach(doc, title, list, fresh, mark);
                    if (fresh.Count > 1 || sets.Count > 1) return CreateMany(doc, title, list, fresh, sets.Count - fresh.Count, mark);
                    pre = fresh[0].ToList(); asked = true;
                }
                // members in any order (Pavel 2026-12-22): the first click may be any of them, then the ones still missing are asked for
                var got = new Element[prompts.Count]; var parts = Pairs.Parts(doc);
                if (pre.Count == prompts.Count)
                    for (int i = 0; i < prompts.Count; i++)
                        got[i] = pre.FirstOrDefault(e => Pairs.Fits(e, prompts[i].Item2) && !parts.Contains(Ids.Value(e.Id)) && !got.Contains(e));
                if (pre.Count == prompts.Count && got.Any(g => g == null) && pre.All(e => Pairs.IsMember(e) && !parts.Contains(Ids.Value(e.Id)))) throw new NotReadyException();   // two beams, two columns
                bool first = got.All(g => g == null);
                while (got.Any(g => g == null))
                {
                    var open = Enumerable.Range(0, prompts.Count).Where(i => got[i] == null).ToList();
                    var cats = open.Select(i => prompts[i].Item2).Distinct().ToList();
                    string text = cats.Count > 1 ? Lang.T(first ? "Click the column or the beam, in any order. To place many connections at once, box-select the members before pressing the button."
                        : "Click the next member.") : Lang.T(prompts[open[0]].Item1);
                    var e = doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, new MemberFilter(parts), text));
                    first = false;
                    if (got.Contains(e)) continue;
                    int slot = open.Cast<int?>().FirstOrDefault(i => Pairs.Fits(e, prompts[i.Value].Item2)) ?? -1;
                    if (slot < 0) { Log.Write("Not ready: " + Pairs.Where(got.Where(g => g != null).Append(e).ToList())); Msg.Info(Lang.T(NotReadyException.Notice)); continue; }
                    got[slot] = e;
                    mark.Show(got.Where(g => g != null));
                }
                members.AddRange(got);
                if (AskConnected(uidoc, members, mark) is Result answered) return answered;
                if (!asked && members.Count == 2 && !Pairs.Connected(doc).Contains(Pairs.Key(members[0].Id, members[1].Id)) && AskPlace(doc, title, list, new List<IList<Element>> { members }, mark) is Result at) return at;
                return CreateOne(doc, title, list, members, mark);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message) + "\n\n" + Lang.T("Details are in") + " " + Log.PathName); return Result.Failed; }
            finally { mark.Dispose(); }
        }

        /// <summary>One column and one beam: the types that suit them, then the sizes.</summary>
        static Result CreateOne(Document doc, string title, List<IConnectionType> list, List<Element> members, Highlight mark)
        {
            CheckGroups(doc, members); if (!Obstacles.Ask(doc, new[] { members })) return Result.Cancelled;
            var ctxs = new Dictionary<IConnectionType, object>();
            var reasons = new Dictionary<IConnectionType, string>(); var refused = new List<OokException>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using (Measure.Scope(doc))
                foreach (var t in list)
                {
                    try { ctxs[t] = t.Analyze(doc, members); }
                    catch (OokException ex) { reasons[t] = ex.Message; refused.Add(ex); }
                }
            Log.Write($"Analysis: {list.Count} types, {clock.ElapsedMilliseconds} ms");
            if (ctxs.Count == 0)
                throw NoFit(refused, reasons);
            mark.Show(members);
            var built = Built(doc, members[0].Id); var notes = new Dictionary<IConnectionType, string>();
            foreach (var t in ctxs.Keys.ToList()) TellBeside(doc, t, ctxs[t], built, reasons, notes);
            var ready = NodeTypes.Suitable(doc, new List<IList<Element>> { members });
            IConnectionType go = null;
            Dictionary<IConnectionType, object> Fits() => ctxs.Where(kv => !reasons.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            while (true)
            {
                var type = go; go = null;   // from "What can be done": straight to its sizes
                if (type == null)
                {
                    var win = new SubtypeWindow(title, list, reasons, null, t => ctxs.TryGetValue(t, out var cx) ? cx : null, notes: notes, ready: Cards(ready, (t, _) => t != null && ctxs.TryGetValue(t, out var cx) ? cx : null));
                    if (win.ShowDialog() != true || win.Selected == null && win.Ready == null) return Result.Cancelled;
                    if (win.Ready is ReadyType rt) { mark.Clear(); return PlaceReady(doc, rt, mark); }
                    type = win.Selected;
                }
                var ctx = ctxs[type];
                var host = MakeHost(doc, type, ctx); OfferOthers(host, doc, type, ctx, Fits);
                mark.Show(type, ctx, members);
                var pw = new ParamWindow(type, type.Fields(doc, ctx), host.Defaults(), v => type.Evaluate(ctx, v), false, host, ctx: ctx, back: true);
                if (pw.ShowDialog() == true && pw.Result == ParamResult.Back) { go = pw.Go; mark.Show(members); continue; }
                if (pw.Result != ParamResult.Ok) return Result.Cancelled;
                mark.Clear();
                return Commit(doc, type, members, pw, host, null, mark);
            }
        }

        /// <summary>The members have a connection already: a second one would stand in the first (Pavel 2026-12-24). null: build another one all the same.</summary>
        static Result? AskConnected(UIDocument uidoc, IList<Element> members, Highlight mark)
        {
            var doc = uidoc.Document; if (members.Count < 2) return null;
            var old = ConnectionStore.All(doc).FirstOrDefault(r => r.Members.Count > 1 && r.Members[0] == members[0].Id && r.Members.Contains(members[1].Id)); if (old == null) return null;
            mark.Show(old.Parts.Concat(old.Members).Select(doc.GetElement));
            string name = old.Params.S(NodeTypes.TypeKey) is string t && t != "" ? t : Registry.Code(old.Kind) ?? old.Kind;
            var td = new TaskDialog("Ook") { MainInstruction = Lang.T("These members already have a connection") + ": " + name, CommonButtons = TaskDialogCommonButtons.Cancel };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Edit or replace it"));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Build one more connection"), Lang.T("The first one stays: the parts of the two can overlap."));
            var a = td.Show();
            if (a == TaskDialogResult.CommandLink2) return null;
            return a == TaskDialogResult.CommandLink1 ? Edit(uidoc, old, mark) : Result.Cancelled;
        }

        /// <summary>Mass placement: one subtype and one set of values (or a template) for many places. Values marked Auto are
        /// computed for every place from its own members; every place is checked before building and places with errors are skipped.</summary>
        /// <summary>True during mass placement (box selection): subtypes that join several places into one connection
        /// (beams on several sides of a tube) accept only one place per group.</summary>
        public static bool Mass;
        /// <summary>Mass placement: how many beams each subtype takes (by kind), for the recommendations.</summary>
        public static readonly Dictionary<string, int> Covered = new Dictionary<string, int>();

        static Result CreateMany(Document doc, string title, List<IConnectionType> list, List<IList<Element>> sets, int already, Highlight mark)
        {
            Mass = true;
            try { return CreateManyInner(doc, title, list, sets, already, mark); }
            finally { Mass = false; Covered.Clear(); }
        }

        static Result CreateManyInner(Document doc, string title, List<IConnectionType> list, List<IList<Element>> sets, int already, Highlight mark)
        {
            if (!Obstacles.Ask(doc, sets)) return Result.Cancelled;
            // which subtype fits which place
            var ctxs = new Dictionary<IConnectionType, Dictionary<int, object>>();
            var reasons = new Dictionary<IConnectionType, string>();
            var counts = new Dictionary<IConnectionType, string>(); Covered.Clear(); var refused = new List<OokException>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using (Measure.Scope(doc)) // nothing changes in the model until the windows are closed
                foreach (var t in list)
                {
                    var fit = new Dictionary<int, object>(); string why = null;
                    for (int i = 0; i < sets.Count; i++)
                    {
                        try { fit[i] = t.Analyze(doc, sets[i]); }
                        catch (OokException ex) { why = why ?? ex.Message; refused.Add(ex); }
                        catch (Exception ex) { Log.Write(ex.ToString()); why = why ?? ex.Message; }
                    }
                    ctxs[t] = fit;
                    if (fit.Count == 0) reasons[t] = why;
                    else
                    {
                        // one connection may take several beams: beams are counted, so the types can be compared (Pavel 2026-12-23)
                        var beams = new HashSet<string>(fit.SelectMany(kv => BeamsOf(t, kv.Value, sets[kv.Key])));
                        Covered[t.Kind] = beams.Count;
                        counts[t] = Lang.T("Connections") + ": " + fit.Count + " · " + Lang.T("beams") + ": " + beams.Count + " / " + sets.Count;
                    }
                }
            Log.Write($"Analysis: {sets.Count} places, {list.Count} types, {clock.ElapsedMilliseconds} ms");
            if (reasons.Count == list.Count)
                throw NoFit(refused, reasons);
            var known = NodeTypes.Suitable(doc, sets);
            bool Mixed(IConnectionType t) => ctxs.TryGetValue(t, out var all) && Registry.Mixed(all.Values);
        choose:
            mark.Show(sets.SelectMany(m => m));
            var win = new SubtypeWindow(title, list, reasons, counts, t => ctxs[t].Count > 0 ? ctxs[t][ctxs[t].Keys.Min()] : null, ready: Cards(known, (t, _) => t != null && ctxs.TryGetValue(t, out var fit) && fit.Count > 0 ? fit[fit.Keys.Min()] : null, sets.Count, Mixed), mixed: Mixed);
            if (win.ShowDialog() != true || win.Selected == null && win.Ready == null) return Result.Cancelled;
            if (win.Ready is ReadyType rt) { mark.Clear(); return PlaceReady(doc, rt, mark, sets); }
            var type = win.Selected;
            var fits = ctxs[type];
            int first = fits.Keys.Min();
            var ctx0 = fits[first];
            var host = MakeHost(doc, type, ctx0);
            mark.Show(fits.SelectMany(kv => type is IAllMembers a ? a.AllMembers(kv.Value) : sets[kv.Key])); // the places this subtype fits
            var pw = new ParamWindow(type, type.Fields(doc, ctx0), host.Defaults(), v => type.Evaluate(ctx0, v), false, host, fits.Count, ctx: ctx0, back: true);
            if (pw.ShowDialog() == true && pw.Result == ParamResult.Back) goto choose;
            if (pw.Result != ParamResult.Ok) return Result.Cancelled;

            // template changed in the window: for these connections only, or for the template (its other connections follow)
            var tpl = host.List.FirstOrDefault(x => x.Name == pw.Values.S(Templates.Key));
            bool updateTemplate = false;
            if (tpl != null && pw.DiffersFromTemplate(tpl))
            {
                int others = ConnectionStore.All(doc).Count(r => r.Kind == tpl.Kind && r.Params.S(Templates.Key) == tpl.Name);
                var td = new TaskDialog("Ook") { MainInstruction = Lang.T("The values differ from the template") + " " + tpl.Name, CommonButtons = TaskDialogCommonButtons.Cancel };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Change the template") + " " + tpl.Name, Lang.T("Its other connections are rebuilt too") + ": " + others);
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Only these connections"), Lang.T("These connections do not follow the template."));
                var a = td.Show();
                if (a == TaskDialogResult.CommandLink1) updateTemplate = true;
                else if (a == TaskDialogResult.CommandLink2) tpl = null;
                else return Result.Cancelled;
            }
            ConnTemplate rule;
            if (tpl == null) rule = new ConnTemplate { Kind = type.Kind, Name = "", Values = pw.TemplateValues(), Auto = pw.AutoKeys };
            else { rule = tpl; if (updateTemplate) { tpl.Values = pw.TemplateValues(); tpl.Auto = pw.AutoKeys; } }

            // check every place first
            var ready = new List<(IList<Element> m, ParamSet p, List<string> beams)>();
            var fitting = new HashSet<string>(); // beams the subtype takes, also as the second, third… beam of a connection
            var skipped = new List<string>();
            foreach (var kv in fits.OrderBy(k => k.Key))
            {
                var p = AutoSize.Resolve(rule, type, doc, kv.Value);
                if (string.IsNullOrEmpty(rule.Name)) p.Remove(Templates.Key);
                if (pw.Values.B(Check.ForceKey)) p.Set(Check.ForceKey, true);
                var err = Check.Blocking(type.Evaluate(kv.Value, p), p);
                var beams = BeamsOf(type, kv.Value, sets[kv.Key]).ToList(); fitting.UnionWith(beams);
                if (err != null) skipped.Add(Pairs.Where(sets[kv.Key]) + ": " + Lang.T(err.Text));
                else ready.Add((sets[kv.Key], p, beams));
            }
            var notFit = sets.Where(m => !fitting.Contains(Pairs.Key(m[0].Id, m[1].Id))).ToList();
            if (ready.Count == 0)
                throw new OokException(Lang.T("The checks fail at every place") + ":\n\n" + string.Join("\n", skipped.Take(20)));
            if (skipped.Count > 0)
            {
                var td = new TaskDialog("Ook")
                {
                    MainInstruction = Lang.T("Ready to build") + ": " + ready.Count + " / " + fits.Count,
                    MainContent = Lang.T("Places with errors are skipped") + ": " + skipped.Count,
                    ExpandedContent = string.Join("\n", skipped.Take(40)),
                    CommonButtons = TaskDialogCommonButtons.Cancel
                };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Build connections") + ": " + ready.Count);
                if (td.Show() != TaskDialogResult.CommandLink1) return Result.Cancelled;
            }

            mark.Clear();
            int done = 0; var connected = new HashSet<string>(); var failed = new List<string>(); string rebuilt = null; bool stopped = false;
            using (var progress = ready.Count > 1 && !Quiet ? new ProgressWindow(ready.Count, "Building connections") : null)
            using (var tg = new TransactionGroup(doc, "Ook: " + type.Title + " ×" + ready.Count))
            {
                tg.Start();
                if (updateTemplate) { host.Save(rule); rebuilt = RebuildTemplate(doc, rule, null, false); }
                Batch = true; BatchNotes.Clear();
                using (NodeTypes.Hold(doc))
                try
                {
                    for (int i = 0; i < ready.Count; i++)
                    {
                        if (progress?.StopRequested == true) { stopped = true; break; }
                        progress?.Report(i, i + " / " + ready.Count);
                        var (m, p, beams) = ready[i];
                        try { Run(doc, type, m, p, null, type.Title); done++; connected.UnionWith(beams); }
                        catch (OokException ex) { failed.Add(Pairs.Where(m) + ": " + Lang.T(ex.Message)); }
                        catch (Exception ex) { Log.Write(ex.ToString()); failed.Add(Pairs.Where(m) + ": " + ex.Message); }
                    }
                }
                finally { Batch = false; }
                var notes = BatchNotes.Distinct().ToList();
                WeldSymbols.Refresh(doc, Views.Open(doc));
                tg.Assimilate();
                BatchNotes.Clear(); BatchNotes.AddRange(notes);
            }

            var msg = (Registry.Code(type.Kind) is string code ? code + " · " : "") + Lang.T(type.Title) + "\n" + Lang.T("Connections built") + ": " + done + "\n" + Lang.T("Beams connected") + ": " + connected.Count + " / " + sets.Count + (stopped ? "\n" + Lang.T("Stopped by the user, the rest is unchanged.") : "");
            var lines = skipped.Concat(failed).ToList();
            if (lines.Count > 0) msg += "\n\n" + Lang.T("Skipped") + ":\n" + string.Join("\n", lines.Take(30)) + (lines.Count > 30 ? "\n…" : "");
            if (notFit.Count > 0) msg += "\n\n" + Lang.T("The subtype does not fit these beams, they stay as they were") + ":\n" + string.Join("\n", notFit.Take(15).Select(Pairs.Where)) + (notFit.Count > 15 ? "\n…" : "");
            if (already > 0) msg += "\n" + Lang.T("Already had a connection") + ": " + already;
            if (rebuilt != null) msg += "\n\n" + rebuilt;
            if (BatchNotes.Count > 0) msg += "\n\n" + Lang.T("Notes") + ":\n" + Lang.T(string.Join("\n", BatchNotes.Take(15)));
            BatchNotes.Clear();
            Log.Write(msg);
            if (!Quiet) Msg.Info(msg);
            return done > 0 ? Result.Succeeded : Result.Cancelled;
        }

        /// <summary>One connection of CreateEach: what is built for a beam, with the ticks and values to start from when it is opened again.</summary>
        internal sealed class Pick { public IConnectionType Type; public ParamSet P; public ConnTemplate Rule; public List<string> Beams; public bool Set; /* values set by a common node that have no field in the window */ public ParamSet Fixed; /* code of the common node it belongs to, e.g. K2 */ public string Common; }

        /// <summary>Marks the values of a connection that stands in the model: unlike one that is only set, it does not adapt to a new one beside it.</summary>
        public const string InModel = "~model";

        /// <summary>Connections already built at this column, as the types beside them need them.</summary>
        internal static List<(IConnectionType type, object ctx, ParamSet p)> Built(Document doc, ElementId column, string except = null)
        {
            var res = new List<(IConnectionType, object, ParamSet)>(); if (Registry.Beside == null) return res;
            foreach (var r in Measure.Of(doc, "connections", () => ConnectionStore.All(doc)).Where(r => r.Id != except && r.Members.Count > 1 && r.Members[0] == column))
                try
                {
                    var m = r.Members.Select(doc.GetElement).ToList();
                    if (m.All(e => e != null) && Registry.Types.TryGetValue(r.Kind, out var t)) res.Add((t, t.Analyze(doc, m), new ParamSet(r.Params) { [InModel] = "1" }));
                }
                catch (OokException) { }
                catch (Exception ex) { Log.Write("Beside " + r.Id + ": " + ex.Message); }
            return res;
        }

        /// <summary>The geometry of a built connection that knows the connections beside it, as when it was set (Pavel 2026-12-24, editing of K1–K6): without them
        /// the Auto sizes would go back to values that meet the neighbours.</summary>
        internal static object AnalyzeBeside(Document doc, IConnectionType type, IList<Element> members, string id)
        {
            var ctx = type.Analyze(doc, members); var no = new Dictionary<IConnectionType, string>();
            TellBeside(doc, type, ctx, Built(doc, members[0].Id, id), no, no);
            return ctx;
        }

        /// <summary>Tells a type about the connections beside it; what comes of it goes to the reasons (greyed card) or the notes.</summary>
        internal static void TellBeside(Document doc, IConnectionType t, object ctx, IList<(IConnectionType type, object ctx, ParamSet p)> others, IDictionary<IConnectionType, string> reasons, IDictionary<IConnectionType, string> notes)
        {
            if (Registry.Beside == null) return;
            try
            {
                var (hard, soft) = Registry.Beside(doc, t, ctx, others);
                if (hard != null) reasons[t] = hard; else if (soft != null) notes[t] = soft;
            }
            catch (Exception ex) { Log.Write($"Beside {t.Kind}: {ex}"); }
        }

        /// <summary>CreateEach: a type for several beams replaces what is already set for one of them. It stays possible, but it is not recommended and says so.</summary>
        internal static void TellTakesOver(IConnectionType type, object ctx, IList<Element> pair, IEnumerable<Pick> picks, IDictionary<IConnectionType, string> notes)
        {
            var mine = new HashSet<string>(BeamsOf(type, ctx, pair));
            if (picks.Any(p => p != null && p.Set && p.Beams.Any(mine.Contains)) && !notes.ContainsKey(type)) notes[type] = "Also takes a beam that is already set and replaces its connection.";
        }

        /// <summary>CreateEach: the connections beside pick k: those built in the model and the other picks that do not share a beam with it.</summary>
        internal static List<(IConnectionType type, object ctx, ParamSet p)> Others(IList<Pick> picks, IList<Dictionary<IConnectionType, object>> ctxs, IEnumerable<string> beams, IEnumerable<(IConnectionType, object, ParamSet)> built)
        {
            var mine = new HashSet<string>(beams);
            return built.Concat(Enumerable.Range(0, picks.Count).Where(k => picks[k] != null && picks[k].Set && ctxs[k].ContainsKey(picks[k].Type) && !picks[k].Beams.Any(mine.Contains)).Select(k => (picks[k].Type, ctxs[k][picks[k].Type], picks[k].P))).ToList();
        }

        /// <summary>CreateEach, all types are chosen: a connection set before the others does not know them yet. Where its sizes do not keep clear of
        /// them, its Auto values are fitted once more; typed values stay.</summary>
        /// <returns>What was changed, one line for each beam, for the message after the build.</returns>
        internal static List<string> FitBeside(Document doc, IList<Pick> picks, IList<Dictionary<IConnectionType, object>> ctxs, IList<(IConnectionType, object, ParamSet)> built)
        {
            var told = new List<string>();
            for (int k = 0; k < picks.Count; k++)
            {
                var pick = picks[k]; if (pick == null || !pick.Set || !ctxs[k].TryGetValue(pick.Type, out var ctx)) continue;
                HashSet<string> Failed() => new HashSet<string>(pick.Type.Evaluate(ctx, new ParamSet(pick.P)).Where(c => c.Level >= Severity.Warning).Select(c => c.Text));
                var was = pick.Type.Defaults(doc, ctx);
                var before = Failed(); var no = new Dictionary<IConnectionType, string>();
                TellBeside(doc, pick.Type, ctx, Others(picks, ctxs, pick.Beams, built), no, no);
                var now = Failed(); if (now.All(before.Contains)) continue;
                // ticks that nobody has touched follow the defaults
                var fresh = pick.Type.Defaults(doc, ctx);
                foreach (var f in pick.Type.Fields(doc, ctx).Where(f => f.Kind == FieldKind.Bool && was.S(f.Key) != fresh.S(f.Key) && pick.P.S(f.Key) == was.S(f.Key))) pick.Rule.Values[f.Key] = fresh[f.Key];
                var p = AutoSize.Resolve(pick.Rule, pick.Type, doc, ctx);
                foreach (var key in new[] { Templates.Key, Check.ForceKey }) if (pick.P.ContainsKey(key)) p[key] = pick.P[key]; else p.Remove(key);
                if (pick.Fixed != null) foreach (var kv in pick.Fixed) p[kv.Key] = kv.Value;
                Log.Write($"Beside others, {Registry.Code(pick.Type.Kind)}: " + string.Join("; ", p.Where(kv => pick.P.S(kv.Key) != kv.Value).Select(kv => $"{kv.Key} {pick.P.S(kv.Key)}→{kv.Value}")) + " for " + string.Join("; ", now.Except(before)));
                var changed = pick.Type.Fields(doc, ctx).Where(f => f.Kind != FieldKind.Info && f.Inner == null && !ParamWindow.SameShown(pick.P.S(f.Key), p.S(f.Key))).Select(f => Lang.T(f.Label) + " " + f.Shown(pick.P.S(f.Key)) + " → " + f.Shown(p.S(f.Key))).ToList();
                if (changed.Count > 0) told.Add(Lang.T("Beam") + " " + (k + 1) + ", " + Lang.T("fitted to the connections beside it") + ": " + string.Join(", ", changed.Take(6)));
                pick.P = p;
            }
            return told;
        }

        /// <summary>One column with 2 to 6 beams (Pavel 2026-12-23): type and sizes are set beam after beam, then everything is built together
        /// as one undo step and checked for overlaps. When one connection can take all the beams (S1m, C1m, D1…), it is offered first.</summary>
        static Result CreateEach(Document doc, string title, List<IConnectionType> list, List<IList<Element>> sets, Highlight mark, List<ConnectionRecord> keep = null)
        {
            var oldOnes = new HashSet<string>();
            int n = sets.Count; var picks = new Pick[n]; bool asked = false; var look = new HashSet<int>();
            CheckGroups(doc, sets.SelectMany(m => m)); if (!Obstacles.Ask(doc, sets)) return Result.Cancelled;
        analyse:
            sets = sets.Select(m => (IList<Element>)m.Select(e => doc.GetElement(e.Id)).ToList()).ToList();
            var keys = sets.Select(m => Pairs.Key(m[0].Id, m[1].Id)).ToList();
            var ctxs = sets.Select(_ => new Dictionary<IConnectionType, object>()).ToList(); var reasons = sets.Select(_ => new Dictionary<IConnectionType, string>()).ToList(); var refused = new List<OokException>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using (Measure.Scope(doc))
                for (int k = 0; k < n; k++)
                    foreach (var t in list)
                        try { ctxs[k][t] = t.Analyze(doc, sets[k]); }
                        catch (OokException ex) { reasons[k][t] = ex.Message; refused.Add(ex); }
                        catch (Exception ex) { Log.Write(ex.ToString()); reasons[k][t] = ex.Message; }
            // the beams whose parts the others have to respect come first (Pavel 2026-12-24: joints to the column flanges, then those to the web)
            if (Registry.Turn != null)
            {
                var o = Enumerable.Range(0, n).OrderBy(k => Registry.Turn(ctxs[k].Values)).ToList();
                sets = o.Select(k => sets[k]).ToList(); keys = o.Select(k => keys[k]).ToList(); ctxs = o.Select(k => ctxs[k]).ToList(); reasons = o.Select(k => reasons[k]).ToList();
            }
            Log.Write($"Analysis: {n} beams at one column, {list.Count} types, {clock.ElapsedMilliseconds} ms");
            if (ctxs.All(x => x.Count == 0))
                throw NoFit(refused, reasons[0]);

            var built = Built(doc, sets[0][0].Id);
            if (keep != null) { asked = true; KeepOld(doc, keep, sets, keys, ctxs, picks, oldOnes); keep = null; }
            if (!asked)
            {
                asked = true;
                var whole = list.Where(t => t is IAllMembers && ctxs[0].TryGetValue(t, out var cx) && !keys.Except(BeamsOf(t, cx, sets[0])).Any()).ToList();
                var plans = Registry.Common?.Invoke(doc, sets, ctxs) ?? new List<CommonPlan>();
                var known = NodeTypes.Suitable(doc, sets).Where(r => r.Type.Beams.Count() == n).ToList();
                while (whole.Count > 0 || plans.Count > 0 || known.Count > 0)
                {
                    mark.Show(sets.SelectMany(m => m));
                    var td = new TaskDialog("Ook") { MainInstruction = Lang.T("Beams selected at one column") + ": " + n, CommonButtons = TaskDialogCommonButtons.Cancel };
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("One connection for all beams"), (known.Count > 0 ? Lang.T("Already in the project") + ": " + string.Join(", ", known.Take(8).Select(r => r.Type.Name)) + "\n" : "") + string.Join(", ", whole.Concat(plans.Select(p => (IConnectionType)p.Node)).Select(t => Registry.Code(t.Kind) ?? Lang.T(t.Title))));
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Each beam its own connection"), Lang.T("Type and sizes are set beam after beam, then everything is built together."));
                    var a = td.Show();
                    if (a == TaskDialogResult.CommandLink2) break;
                    if (a != TaskDialogResult.CommandLink1) return Result.Cancelled;
                    if (plans.Count == 0 && known.Count == 0) return CreateMany(doc, title, whole, sets, 0, mark);
                    var (all, one, sizes, placed) = PickCommon(doc, title, plans, whole, sets, ctxs, built, known);
                    if (placed != null) { mark.Clear(); return PlaceReady(doc, placed, mark); }
                    if (one != null) return CreateMany(doc, title, new List<IConnectionType> { one }, sets, 0, mark);
                    if (all == null) continue;
                    picks = all;
                    if (sizes) foreach (int k in Enumerable.Range(0, n).Where(k => picks[k] != null)) { picks[k].Set = false; look.Add(k); }
                    break;
                }
            }

            bool Taken(int k) => picks.Any(p => p != null && p.Set && p.Beams.Contains(keys[k]));
        more:
            IConnectionType jump = null;   // from "What can be done": straight to the sizes of that type
            while (true)
            {
                int i = Enumerable.Range(0, n).FirstOrDefault(k => !Taken(k) && ctxs[k].Count > 0);
                if (Taken(i) || ctxs[i].Count == 0) break;
                string step = Lang.T("Beam") + " " + (i + 1) + " / " + n;
                mark.Show(sets[i]);
                // what the beams set so far have between the column flanges decides which types can stand beside them (Pavel 2026-12-23)
                var why = new Dictionary<IConnectionType, string>(reasons[i]); var notes = new Dictionary<IConnectionType, string>();
                foreach (var kv in ctxs[i])
                {
                    var others = Others(picks, ctxs, BeamsOf(kv.Key, kv.Value, sets[i]).Concat(new[] { keys[i] }), built);
                    TellBeside(doc, kv.Key, kv.Value, others, why, notes);
                    if (why.ContainsKey(kv.Key) || Registry.SameBeside?.Invoke(kv.Key, kv.Value) != true) continue;
                    // the beams that are not set yet, as if they got the same type (Pavel 2026-12-25: beam 1 was green alone and changed after beam 2)
                    var next = Enumerable.Range(0, n).Where(k => k != i && !Taken(k) && ctxs[k].ContainsKey(kv.Key)).Select(k => { try { return (kv.Key, ctxs[k][kv.Key], kv.Key.Defaults(doc, ctxs[k][kv.Key])); } catch (Exception) { return (null, null, null); } }).Where(x => x.Item1 != null).ToList();
                    if (next.Count > 0) TellBeside(doc, kv.Key, kv.Value, others.Concat(next).ToList(), new Dictionary<IConnectionType, string>(), new Dictionary<IConnectionType, string>());
                }
                foreach (var kv in ctxs[i]) TellTakesOver(kv.Key, kv.Value, sets[i], picks, notes);
                var before = Enumerable.Range(0, i).Reverse().Select(k => picks[k]).FirstOrDefault(p => p != null && p.Set && ctxs[i].ContainsKey(p.Type) && !why.ContainsKey(p.Type));   // the last beam whose type fits this one too
                var go = jump; jump = null;
                bool given = go == null && look.Contains(i) && picks[i] != null;   // a common node has chosen the type: straight to its sizes
                var known = given || go != null ? null : NodeTypes.Suitable(doc, new List<IList<Element>> { sets[i] }, true).Where(r => ctxs[i].ContainsKey(Registry.Types[r.Type.Slots[0].Kind]) && !why.ContainsKey(Registry.Types[r.Type.Slots[0].Kind])).ToList();
                var win = given || go != null ? null : new SubtypeWindow(title, list, why, null, t => ctxs[i].TryGetValue(t, out var cx) ? cx : null, null, (picks[i] ?? before)?.Type.Kind, notes, Cards(known, (t, _) => t != null && ctxs[i].TryGetValue(t, out var cx) ? cx : null));
                if (win != null) win.Title = step + " · " + win.Title;
                if (win != null && (win.ShowDialog() != true || win.Selected == null && win.Ready == null))
                {
                    int ready = picks.Count(p => p != null && p.Set);
                    if (ready == 0) return Result.Cancelled;
                    var td = new TaskDialog("Ook") { MainInstruction = Lang.T("Nothing is built yet"), MainContent = Lang.T("Connections already set") + ": " + ready, CommonButtons = TaskDialogCommonButtons.Cancel };
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Back to the previous beam"));
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Build only the connections already set") + ": " + ready);
                    var a = td.Show();
                    if (a == TaskDialogResult.CommandLink2) break;
                    if (a != TaskDialogResult.CommandLink1) return Result.Cancelled;
                    picks.Last(p => p != null && p.Set).Set = false; continue;
                }
                if (win?.Ready is ReadyType rt)
                {
                    // a type of the project for this beam: its values as they are, the overlap check comes with the building
                    var s = rt.Type.Slots[0]; var t0 = Registry.Types[s.Kind]; NodeTypes.Trouble(doc, s, rt.Places[0].members[0], out var ps);
                    var took = BeamsOf(t0, ctxs[i][t0], sets[i]).ToList(); if (!took.Contains(keys[i])) took.Add(keys[i]);
                    foreach (var p in picks.Where(p => p != null)) p.Common = null;
                    foreach (var p in picks.Where(p => p != null && p.Beams.Intersect(took).Any())) p.Set = false;
                    picks[i] = new Pick { Type = t0, P = ps, Beams = took, Set = true, Rule = new ConnTemplate { Kind = s.Kind, Name = "", Values = new ParamSet(ps) } };
                    continue;
                }
                var type = go ?? (given ? picks[i].Type : win.Selected); var ctx = ctxs[i][type];
                var beams = BeamsOf(type, ctx, sets[i]).ToList(); if (!beams.Contains(keys[i])) beams.Add(keys[i]);
                var from = new[] { picks[i], before }.FirstOrDefault(p => p != null && p.Type.Kind == type.Kind)?.Rule;
                var host = MakeHost(doc, type, ctx); var start = host.Defaults(); int beam = i;
                OfferOthers(host, doc, type, ctx, () => ctxs[beam].Where(kv => !why.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
                if (from != null)
                {
                    start = AutoSize.Resolve(from, type, doc, ctx);
                    if (from.Name == "") { start.Remove(Templates.Key); host.Start = from; }
                }
                bool last = Enumerable.Range(0, n).All(k => Taken(k) || beams.Contains(keys[k]) || ctxs[k].Count == 0);
                host.Step = step; host.OkText = last ? Lang.T("Build all") : Lang.T("Next beam");
                mark.Show(type, ctx, sets[i]);
                var pw = new ParamWindow(type, type.Fields(doc, ctx), start, v => type.Evaluate(ctx, v), false, host, ctx: ctx, back: true);
                if (pw.ShowDialog() != true || pw.Result == ParamResult.Back || pw.Result != ParamResult.Ok) { jump = pw.Go; look.Remove(i); continue; }   // to the cards of this beam
                var tpl = host.List.FirstOrDefault(x => x.Name == pw.Values.S(Templates.Key));
                if (tpl == null || pw.DiffersFromTemplate(tpl)) pw.Values.Remove(Templates.Key);
                var kept = given ? picks[i].Fixed : null; string common = given ? picks[i].Common : null; look.Remove(i);
                if (!given) foreach (var o in picks.Where(o => o != null)) o.Common = null;
                if (kept != null) foreach (var kv in kept) pw.Values[kv.Key] = kv.Value;
                if (!given) foreach (var o in picks.Where(o => o?.Fixed != null)) { foreach (var key in o.Fixed.Keys) { o.P.Remove(key); o.Rule.Values.Remove(key); } o.Fixed = null; }   // no longer that common node
                // a type for several beams takes over the beams that were set on their own
                foreach (var p in picks.Where(p => p != null && p.Beams.Intersect(beams).Any())) p.Set = false;
                picks[i] = new Pick { Type = type, P = pw.Values, Beams = beams, Set = true, Fixed = kept, Common = common, Rule = new ConnTemplate { Kind = type.Kind, Name = pw.Values.S(Templates.Key) ?? "", Values = pw.TemplateValues(), Auto = pw.AutoKeys } };
            }

            // an old connection that cannot stand beside the new ones: its beam gets another type
            for (int k = 0; k < n; k++)
                if (picks[k] != null && picks[k].Set && oldOnes.Remove(keys[k]) && ctxs[k].TryGetValue(picks[k].Type, out var kc))
                {
                    var no = new Dictionary<IConnectionType, string>(); TellBeside(doc, picks[k].Type, kc, Others(picks, ctxs, picks[k].Beams, built), no, new Dictionary<IConnectionType, string>());
                    if (!no.TryGetValue(picks[k].Type, out var hard)) continue;
                    Msg.Info(Lang.T("Beam") + " " + (k + 1) + ": " + (Registry.Code(picks[k].Type.Kind) ?? "") + " " + Lang.T("does not fit beside the new connections, take another type for it") + ".\n\n" + Lang.T(hard));
                    picks[k].Set = false; goto more;
                }
            mark.Clear();
            var told = FitBeside(doc, picks, ctxs, built);
            var order = Enumerable.Range(0, n).Where(k => picks[k] != null && picks[k].Set).ToList(); string msg;
            using (var tg = new TransactionGroup(doc, "Ook: " + title + " ×" + order.Count))
            {
                tg.Start();
                // the connections of a common node are one node with one type
                string whole = order.Select(k => picks[k].Common).Distinct().Count() == 1 && order.Count > 1 ? picks[order[0]].Common : null;
                Dictionary<int, List<string>> bad; List<string> advice; int failed; List<string> named;
                using (NodeTypes.Hold(doc)) (bad, advice, failed) = BuildEach(doc, order.Select(k => (sets[k], picks[k])).ToList(), whole);
                named = BuiltNames(doc, sets[0][0].Id, order.SelectMany(k => sets[k].Skip(1)).Select(b => b.Id));
                mark.Clear(); // the view shows what was built while the question is open
                if (bad.Count > 0)
                {
                    int worst = order[bad.Keys.Max()];
                    var td = new TaskDialog("Ook")
                    {
                        MainInstruction = Lang.T(failed > 0 ? "Not every connection could be built" : "The connections overlap"),
                        MainContent = Lang.T(string.Join("\n", bad.OrderBy(b => b.Key).SelectMany(b => b.Value).Distinct())) + (advice.Count == 0 ? "" : "\n\n" + Lang.T("What to do") + ":\n" + string.Join("\n", advice.Select((a, j) => (j + 1) + ". " + Lang.T(a)))),
                        CommonButtons = TaskDialogCommonButtons.Cancel
                    };
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Change the connection of one beam") + ": " + Lang.T("Beam") + " " + (worst + 1) + ", " + (Registry.Code(picks[worst].Type.Kind) ?? ""), Lang.T("The other connections keep their type and sizes."));
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Go through all beams again"), Lang.T("Each window opens with the values you have set."));
                    if (failed < order.Count) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, Lang.T("Keep it and correct it by hand"), Lang.T("The last resort, when no other type fits. The status stays red while the parts overlap."));
                    var a1 = td.Show();
                    if (a1 != TaskDialogResult.CommandLink3) { tg.RollBack(); BatchNotes.Clear(); }
                    if (a1 == TaskDialogResult.CommandLink1) { picks[worst].Set = false; goto analyse; }
                    if (a1 == TaskDialogResult.CommandLink2) { foreach (var p in picks.Where(p => p != null)) p.Set = false; goto analyse; }
                    if (a1 != TaskDialogResult.CommandLink3) return Result.Cancelled;
                }
                var notes = told.Concat(BatchNotes).Distinct().ToList();
                WeldSymbols.Refresh(doc, Views.Open(doc));
                tg.Assimilate(); BatchNotes.Clear();
                var missed = Enumerable.Range(0, n).Where(k => !Taken(k)).Select(k => Pairs.Where(sets[k])).ToList();
                msg = Lang.T("Connections built") + ": " + (order.Count - failed) + " (" + string.Join(", ", order.Select(k => Registry.Code(picks[k].Type.Kind) ?? Lang.T(picks[k].Type.Title))) + ")" + (named.Count > 0 ? ". " + Lang.T("Node type") + ": " + string.Join(", ", named.Select(x => x + NodeTypes.About(doc, x))) : "");
                Log.Write(msg + "; " + string.Join("; ", notes));
                if (notes.Count == 0 && missed.Count == 0) Msg.Toast(msg + ". " + Lang.T("Undo: Ctrl+Z"));
                else Msg.Info(msg + (missed.Count > 0 ? "\n\n" + Lang.T("These beams stay as they were") + ":\n" + string.Join("\n", missed) : "")
                    + (notes.Count > 0 ? "\n\n" + Lang.T("Notes") + ":\n" + Lang.T(string.Join("\n", notes.Take(15))) : "") + "\n\n" + Lang.T("Undo: Ctrl+Z"));
            }
            return Result.Succeeded;
        }

        /// <summary>CreateEach at a place that had a node: its connections as they were, already set. Values equal to the automatic ones stay automatic. A
        /// connection to the column web leaves the cap plate to the new beams at the column flanges.</summary>
        static void KeepOld(Document doc, List<ConnectionRecord> old, List<IList<Element>> sets, List<string> keys, List<Dictionary<IConnectionType, object>> ctxs, Pick[] picks, HashSet<string> kept)
        {
            var took = new HashSet<string>(old.SelectMany(r => r.Members.Skip(1).Select(b => Pairs.Key(r.Members[0], b))));
            bool main = Registry.Turn != null && Enumerable.Range(0, sets.Count).Any(k => !took.Contains(keys[k]) && ctxs[k].Count > 0 && Registry.Turn(ctxs[k].Values) == 0);
            foreach (var r in old)
                try
                {
                    int i = keys.IndexOf(Pairs.Key(r.Members[0], r.Members[1])); var type = Registry.Types[r.Kind]; if (i < 0 || !ctxs[i].TryGetValue(type, out var ctx)) continue;
                    var def = AutoSize.Defaults(type, doc, ctx); var rule = new ConnTemplate { Kind = r.Kind, Name = "", Values = new ParamSet() };
                    foreach (var f in type.Fields(doc, ctx).Where(f => f.Kind != FieldKind.Info && r.Params.ContainsKey(f.Key)))
                    { rule.Values[f.Key] = r.Params.S(f.Key); if (f.Kind != FieldKind.Bool && ParamWindow.Same(r.Params.S(f.Key), def.S(f.Key))) rule.Auto.Add(f.Key); }
                    if (main && Registry.Turn(ctxs[i].Values) == 1 && rule.Values.ContainsKey("cap")) { rule.Values["cap"] = "0"; rule.Auto.Remove("cap"); }
                    var p = AutoSize.Resolve(rule, type, doc, ctx); p.Remove(Templates.Key); if (r.Params.B(Check.ForceKey)) p.Set(Check.ForceKey, true);
                    picks[i] = new Pick { Type = type, P = p, Rule = rule, Beams = r.Members.Skip(1).Select(b => Pairs.Key(r.Members[0], b)).ToList(), Set = true }; kept.Add(keys[i]);
                }
                catch (OokException ex) { Log.Write("Old connection " + r.Id + " is set anew: " + ex.Message); }
        }

        /// <summary>No type fits. What the user can change in the model is told (one line per kind, the widest limit); for anything else, and always when
        /// the members themselves are not supported, only the notice that the connection is not ready. The full list goes to the log (Pavel 2026-12-25).</summary>
        internal static OokException NoFit(IList<OokException> refused, IDictionary<IConnectionType, string> reasons)
        {
            Log.Write("No connection type fits: " + Why(reasons));
            var fix = refused.OfType<FixableException>().GroupBy(x => x.Kind).Select(g => g.OrderByDescending(x => x.Limit).First()).ToList();
            if (refused.Any(x => x is NotReadyException) || fix.Count == 0) return new NotReadyException();
            return new OokException("No connection type fits these members:\n\n" + string.Join("\n", fix.Take(3).Select(x => "• " + Lang.T(x.Message))));
        }

        /// <summary>Why no type fits: an equal reason is told once, with the types it holds for (Pavel 2026-12-24: 48 lines before).</summary>
        static string Why(IDictionary<IConnectionType, string> reasons) => string.Join("\n", reasons.GroupBy(kv => kv.Value).OrderByDescending(g => g.Count()).Select(g =>
            "• " + Lang.T(g.Key) + (g.Count() == reasons.Count ? "" : g.Count() == 1 ? " (" + (Registry.Code(g.First().Key.Kind) ?? Lang.T(g.First().Key.Title)) + ")" : " (" + string.Join(", ", g.Select(kv => Registry.Code(kv.Key.Kind) ?? Lang.T(kv.Key.Title)).Take(12)) + (g.Count() > 12 ? ", …" : "") + ")")));

        /// <summary>Builds the connections of CreateEach inside the open group. bad: position in the list → overlaps or the reason why it was not built.</summary>
        internal static (Dictionary<int, List<string>> bad, List<string> advice, int failed) BuildEach(Document doc, List<(IList<Element> m, Pick pick)> todo, string node = null)
        {
            var bad = new Dictionary<int, List<string>>(); var advice = new List<string>(); int failed = 0;
            Batch = true; BatchNotes.Clear(); string nid = Guid.NewGuid().ToString("N");
            try
            {
                for (int j = 0; j < todo.Count; j++)
                {
                    var (m, pick) = todo[j];
                    try
                    {
                        var p = new ParamSet(pick.P); if (node != null) NodeTypes.Join(p, nid, j, node);
                        Run(doc, pick.Type, m, p, null, pick.Type.Title);
                        if (Neighbours.LastOverlaps.Count == 0) continue;
                        bad[j] = Neighbours.LastOverlaps.ToList(); advice.AddRange(Neighbours.LastAdvice.Where(a => !advice.Contains(a)));
                    }
                    catch (OokException ex) { failed++; bad[j] = new List<string> { Pairs.Where(m) + ": " + ex.Message }; }
                    catch (Exception ex) { Log.Write(ex.ToString()); failed++; bad[j] = new List<string> { Pairs.Where(m) + ": " + ex.Message }; }
                }
            }
            finally { Batch = false; }
            return (bad, advice, failed);
        }

        /// <summary>Column + beam keys of the beams a connection takes: a subtype for several beams finds the others itself.</summary>
        internal static IEnumerable<string> BeamsOf(IConnectionType type, object ctx, IList<Element> pair) =>
            type is IAllMembers a ? a.AllMembers(ctx).Skip(1).Select(b => Pairs.Key(pair[0].Id, b.Id)) : new[] { Pairs.Key(pair[0].Id, pair[1].Id) };

        /// <summary>Members of the user's own model groups: with one copy of the group Revit allows the change, with more it refuses.</summary>
        static void CheckGroups(Document doc, IEnumerable<Element> members)
        {
            foreach (var m in members)
                if (doc.GetElement(m.GroupId) is Group g && g.GroupType != null && g.GroupType.Groups.Size > 1)
                    throw new OokException("A selected member is in a model group that is placed more than once. Revit lets members of such a group be trimmed only in the group editor, for all copies at once. Ungroup it (Modify, Ungroup) or duplicate its group type for this place, then build the connection.");
            foreach (var m in members) if (Obstacles.Stop(doc, m) is string why) throw new OokException(why);
        }

        /// <summary>Builds (or rebuilds when old != null) one connection as a single undo step.</summary>
        public static ConnectionRecord Run(Document doc, IConnectionType type, IList<Element> members, ParamSet p, ConnectionRecord old, string title, HandMode hand = HandMode.Keep)
        {
            Schedules.Rebuilding(doc, old);
            if (!Quiet) Warnings.Clear();
            CheckGroups(doc, members); NodeTypes.Mark(p, old, type.Kind);
            // corrections made by hand are never lost without a word: they are repeated on the new parts
            old = old?.Copy();   // a build that fails is rolled back, the caller's record stays as the model has it
            HandEdits.Set byHand = null;
            if (old != null && hand != HandMode.Drop)
                try { byHand = hand == HandMode.Accepted ? HandEdits.Accepted(old) : HandEdits.Diff(doc, old); } catch (Exception ex) { Log.Write("Hand edits: " + ex); }
            ConnectionRecord result;
            Log.Write($"Run {type.Kind}: " + string.Join("; ", p.Select(kv => kv.Key + "=" + kv.Value)));
            using (var tg = new TransactionGroup(doc, "Ook: " + type.Title))
            {
                tg.Start();
                using (Prof.Step("prepare families")) {
                Families.WeldRingFamily.PrepareFor(doc, members, p.B("welds")); // round tubes: ring weld family (own transactions)
                Families.WeldButtFamily.PrepareFor(doc, p);             // butt welds: one family per seam size (own transactions)
                type.Prepare(doc, p); // may load families in its own transactions
                ShopParams.Ensure(doc); // Ook Ship Mark / Ook Status (own transaction the first time)
                }
                using (var t = new Transaction(doc, "Ook: " + type.Title))
                {
                    Begin(t);
                    if (old != null) using (Prof.Step("old removed")) { type.Restore(doc, old); DeleteParts(doc, old); doc.Regenerate(); }
                    else ClearLost(doc, members);
                    object ctx; using (Prof.Step("analyze")) ctx = type.Analyze(doc, members);
                    var rec = new ConnectionRecord { Id = old?.Id ?? Guid.NewGuid().ToString("N"), Kind = type.Kind, Params = p, Members = members.Select(m => m.Id).ToList() };
                    if (old != null) rec.State = old.State; // keep original member state from the first build
                    Place.WorkPlanes.Clear();
                    using (Prof.Step("neighbours read")) Neighbours.Begin(doc, rec);
                    if (Registry.BeforeBuild?.Invoke(doc, ctx, rec) == true) ctx = type.Analyze(doc, members); // a member changed
                    var keep = new ParamSet(rec.State); int notes = Warnings.Count; Element main;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start(); using (Prof.Step("build parts")) { Place.ForgetParts(); main = type.Build(doc, ctx, p, rec); Place.Settle(doc); } using (Prof.Step("regenerate")) doc.Regenerate();
                        double more; using (Prof.Step("column top")) more = Registry.TopShort?.Invoke(doc, ctx, rec) ?? 0;
                        if (more <= 0) st.Commit();
                        else
                        {
                            // the column ends too low for this connection: it is lengthened first, then everything is built once more
                            st.RollBack();
                            rec.State = keep; rec.Parts.Clear(); Warnings.RemoveRange(notes, Warnings.Count - notes); Place.WorkPlanes.Clear();
                            Registry.Lengthen(doc, ctx, rec, more);
                            ctx = type.Analyze(doc, members); Neighbours.Begin(doc, rec); Place.ForgetParts();
                            main = type.Build(doc, ctx, p, rec); Place.Settle(doc);
                        }
                    }
                    Neighbours.End(rec);
                    if (Place.WorkPlanes.Count > 0) rec.State[WorkPlanesKey] = string.Join(",", Place.WorkPlanes.Select(Ids.Value));
                    else rec.State.Remove(WorkPlanesKey);
                    using (Prof.Step("bolt holes")) try { Warnings.AddRange(BoltHoles.Cut(doc, rec)); } catch (Exception ex) { Log.Write("Bolt holes: " + ex); Warnings.Add("Bolt holes were not made: " + ex.Message); }
                    using (Prof.Step("status")) Status.AfterBuild(doc, type, ctx, p, rec, Flow.Warnings.ToList()); // erection checks, ship marks, status
                    try { p[NodeTypes.InfoKey] = string.Join(",", type.Fields(doc, ctx).Where(f => f.Kind == FieldKind.Info).Select(f => f.Key)); } catch (Exception ex) { Log.Write("Info fields: " + ex.Message); }
                    using (Prof.Step("stamp")) HandEdits.Stamp(doc, rec);
                    using (Prof.Step("save")) ConnectionStore.Save(doc, rec, main);
                    if (byHand?.Any == true)
                    {
                        var parts = rec.Parts.ToList(); var state = new ParamSet(rec.State);
                        using (var st = new SubTransaction(doc))
                        {
                            st.Start();
                            try { HandEdits.Apply(doc, rec, byHand); st.Commit(); }
                            catch (Exception ex)
                            {
                                if (!(ex is OokException)) Log.Write("Hand edits: " + ex);
                                st.RollBack(); rec.Parts = parts; rec.State = state;
                                Warnings.Add("The corrections made by hand could not be kept, make them again: " + ex.Message);
                            }
                        }
                    }
                    using (Prof.Step("commit")) Commit(t);
                    result = rec;
                }
                if (byHand?.Any != true) HandEdits.PutBack(doc, result);
                using (Prof.Step("detail levels")) Families.DetailLevels.Update(doc); // families loaded by an older build: bolts at Medium, no welds at Coarse
                using (Prof.Step("section colours")) if (!Quiet && AfterBuild != null)
                    foreach (Action<Document, ConnectionRecord> h in AfterBuild.GetInvocationList())
                    {
                        // a failure here must never undo the connection itself
                        try { h(doc, result); } catch (Exception ex) { Log.Write("AfterBuild: " + ex); }
                    }
                if (!Quiet)
                    using (Prof.Step("status colours")) try { Status.Recolor(doc, result); } catch (Exception ex) { Log.Write("Status colours: " + ex); }
                if (!Quiet)
                    using (Prof.Step("node views")) try { NodeViews.RefreshWelds(doc, result.Id); } catch (Exception ex) { Log.Write("Node views: " + ex); }
                using (Prof.Step("node type"))
                using (NodeTypes.Hold(doc))
                {
                    NodeTypes.Touch(doc, result);
                    if (old != null) Neighbours.Refresh(doc); // connections that used its stiffeners
                }
                if (!Batch && !NodeTypes.Off && ConnectionStore.Load(doc, result.Id) is ConnectionRecord named) NodeTypes.Carry(named.Params, result.Params);
                if (!Quiet && !Batch) WeldSymbols.Refresh(doc, Views.Open(doc));
                using (Prof.Step("assimilate")) tg.Assimilate();
            }
            Native.Rest();
            string tk = result.Params.S(NodeTypes.TypeKey) ?? "";
            ShowWarnings(type, old != null, tk == "" || Batch || Quiet ? tk : tk + NodeTypes.About(doc, tk));
            return result;
        }

        /// <summary>Starts a transaction that changes members: Revit's warnings are collected, broken geometry joins are released.</summary>
        internal static void Begin(Transaction t)
        {
            var fo = t.GetFailureHandlingOptions(); fo.SetFailuresPreprocessor(new WarningCollector()); t.SetFailureHandlingOptions(fo);
            t.Start();
        }

        /// <summary>Commits it. Revit may refuse (its error window was cancelled): then nothing was built, and the caller must not go on as if it was.</summary>
        internal static void Commit(Transaction t)
        {
            if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the change, the model was not changed.");
        }

        static TemplateHost MakeHost(Document doc, IConnectionType type, object ctx)
        {
            ParamSet def = null;   // computed once per window: every change in it starts from these
            return new TemplateHost
            {
                Kind = type.Kind,
                Code = Registry.Code(type.Kind),
                List = Templates.Of(doc, type.Kind),
                Defaults = () => new ParamSet(def ?? (def = AutoSize.Defaults(type, doc, ctx))),
                Save = t => { using (var tr = new Transaction(doc, "Ook: template " + t.Name)) { tr.Start(); Templates.Save(doc, t); tr.Commit(); } }
            };
        }

        /// <summary>Builds the connection from the window. If it uses a template and the values were changed, asks whether the
        /// change is for this connection only (it leaves the template) or for the template (all its connections are rebuilt).</summary>
        static Result Commit(Document doc, IConnectionType type, IList<Element> members, ParamWindow pw, TemplateHost host, ConnectionRecord old, Highlight mark, HandMode hand = HandMode.Keep)
        {
            var p = pw.Values;
            var t = host.List.FirstOrDefault(x => x.Name == p.S(Templates.Key));
            if (t == null || !pw.DiffersFromTemplate(t)) return Finish(doc, Run(doc, type, members, p, old, type.Title, hand), members, old != null, mark);

            int others = ConnectionStore.All(doc).Count(r => r.Kind == t.Kind && r.Params.S(Templates.Key) == t.Name && r.Id != old?.Id);
            var td = new TaskDialog("Ook")
            {
                MainInstruction = Lang.T("The values differ from the template") + " " + t.Name,
                CommonButtons = TaskDialogCommonButtons.Cancel
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Change the template") + " " + t.Name,
                Lang.T("Its other connections are rebuilt too") + ": " + others);
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Only this connection"),
                Lang.T("This connection no longer follows the template."));
            var answer = td.Show();
            if (answer == TaskDialogResult.CommandLink2)
            {
                p.Remove(Templates.Key);
                return Finish(doc, Run(doc, type, members, p, old, type.Title, hand), members, old != null, mark);
            }
            if (answer != TaskDialogResult.CommandLink1) return Result.Cancelled;

            t.Values = pw.TemplateValues(); t.Auto = pw.AutoKeys;
            ConnectionRecord rec;
            using (var tg = new TransactionGroup(doc, "Ook: template " + t.Name))
            {
                tg.Start();
                host.Save(t);
                List<string> overlaps, advice;
                using (NodeTypes.Hold(doc))
                {
                    rec = Run(doc, type, members, p, old, type.Title, hand);
                    overlaps = Neighbours.LastOverlaps.ToList(); advice = Neighbours.LastAdvice.ToList();
                    RebuildTemplate(doc, t, rec?.Id);
                }
                Neighbours.LastOverlaps.Clear(); Neighbours.LastOverlaps.AddRange(overlaps); Neighbours.LastAdvice.Clear(); Neighbours.LastAdvice.AddRange(advice);
                tg.Assimilate();
            }
            return Finish(doc, rec, members, old != null, mark);
        }

        /// <summary>Rebuilds every connection of a template with its current values (members keep their own Auto values).
        /// A connection whose checks fail with the new values is left as it is and listed in the report.</summary>
        public static string RebuildTemplate(Document doc, ConnTemplate t, string skipId, bool show = true)
        {
            if (!Registry.Types.TryGetValue(t.Kind, out var type)) return null;
            var list = ConnectionStore.All(doc).Where(r => r.Kind == t.Kind && r.Params.S(Templates.Key) == t.Name && r.Id != skipId).ToList();
            if (list.Count == 0) return null;
            int done = 0, at = 0; bool stopped = false; var skipped = new List<string>();
            bool batch = Batch; Batch = true; BatchNotes.Clear();
            using (var progress = list.Count > 1 && !Quiet ? new ProgressWindow(list.Count, "Rebuilding connections") : null)
            using (NodeTypes.Hold(doc))
            try
            {
                foreach (var r in list)
                {
                    if (progress?.StopRequested == true) { stopped = true; break; }
                    progress?.Report(at, at + " / " + list.Count); at++;
                    string where = string.Join(" / ", r.Members.Select(m => Ids.Value(m).ToString()));
                    try
                    {
                        var members = r.Members.Select(doc.GetElement).ToList();
                        if (members.Any(m => m == null)) { skipped.Add(where + ": " + Lang.T("A member of this connection was deleted.")); continue; }
                        if (IsByHand(doc, r)) { skipped.Add(where + ": " + Lang.T(ByHandText)); continue; }
                        var ctx = AnalyzeBeside(doc, type, members, r.Id);
                        var p = AutoSize.Resolve(t, type, doc, ctx);
                        if (r.Params.B(Check.ForceKey)) p.Set(Check.ForceKey, true);
                        var err = Check.Blocking(type.Evaluate(ctx, p), p);
                        if (err != null) { skipped.Add(where + ": " + Lang.T(err.Text)); continue; }
                        Run(doc, type, members, p, r, type.Title);
                        done++;
                    }
                    catch (OokException ex) { skipped.Add(where + ": " + Lang.T(ex.Message)); }
                    catch (Exception ex) { Log.Write(ex.ToString()); skipped.Add(where + ": " + ex.Message); }
                }
            }
            finally { Batch = batch; }
            WeldSymbols.Refresh(doc, Views.Open(doc));
            var msg = Lang.T("Template") + " " + t.Name + ": " + Lang.T("connections rebuilt") + " " + done + " / " + list.Count + (stopped ? "\n" + Lang.T("Stopped by the user, the rest is unchanged.") : "");
            if (skipped.Count > 0) msg += "\n\n" + Lang.T("Left unchanged (the checks fail with the new values)") + ":\n" + string.Join("\n", skipped.Take(30));
            if (BatchNotes.Count > 0) msg += "\n\n" + Lang.T("Notes") + ":\n" + Lang.T(string.Join("\n", BatchNotes.Distinct().Take(15)));
            Log.Write(msg);
            if (show && !Quiet) Msg.Info(msg);
            return msg;
        }

        public const string WorkPlanesKey = "workplanes";
        public static void DeleteParts(Document doc, ConnectionRecord r)
        {
            var ids = r.Parts.Where(id => doc.GetElement(id) != null && !r.Members.Contains(id)).ToList();
            if (r.State != null && r.State.TryGetValue(WorkPlanesKey, out var wp) && !string.IsNullOrEmpty(wp))
                foreach (var v in wp.Split(',')) if (long.TryParse(v, out var n)) { var id = Ids.Make(n); var e = doc.GetElement(id); if (e is ReferencePlane || Families.CutterFamily.Is(e)) ids.Add(id); }
            if (ids.Count > 0) doc.Delete(ids);
            ConnectionStore.DropKeeper(doc, r);
        }

        /// <summary>Of an earlier connection between the same members every part was deleted by hand: the members get back what it took from them.</summary>
        static void ClearLost(Document doc, IList<Element> members)
        {
            foreach (var r in ConnectionStore.Lost(doc).Where(r => r.Members[0] == members[0].Id && r.Members.Skip(1).Any(m => members.Any(x => x.Id == m)) && Registry.Types.ContainsKey(r.Kind)))
            {
                Registry.Types[r.Kind].Restore(doc, r); DeleteParts(doc, r); doc.Regenerate(); Log.Write("Rest of a connection deleted by hand cleared: " + r.Kind);
            }
        }

        /// <summary>The connection of the selected element, or of one the user picks (any part, or a member with a single connection).</summary>
        public static ConnectionRecord PickConnection(UIDocument uidoc)
        {
            var doc = uidoc.Document; Adopt.All(doc);
            var part = uidoc.Selection.GetElementIds().FirstOrDefault(x => ConnectionStore.IdOf(doc.GetElement(x)) != null); string id = part == null ? null : ConnectionStore.IdOf(doc.GetElement(part));
            if (id == null)
            {
                var r = uidoc.Selection.PickObject(ObjectType.Element, Lang.T("Select a plate, bolt or weld of the connection (or a member)"));
                var e = doc.GetElement(r);
                id = ConnectionStore.IdOf(e); part = e.Id;
                if (id == null)
                {
                    var list = ConnectionStore.ConnectionsOfMember(doc, e.Id);
                    if (list.Count == 1) id = list[0];
                    else if (list.Count == 0 && ConnectionStore.Lost(doc).FirstOrDefault(r => r.Members.Contains(e.Id)) is ConnectionRecord lost) { AskLost(doc, new List<ConnectionRecord> { lost }); return null; }
                    else if (list.Count > 1) throw new OokException("This member has several connections. Select a plate, bolt or weld of the one to edit.");
                }
            }
            if (id == null) throw new OokException("This element is not part of an Ook connection. Click a plate, bolt or weld made by Ook.");
            var rec = ConnectionStore.Load(doc, id) ?? throw new OokException("The data of this connection is lost: its main plate was deleted. Undo with Ctrl+Z, or delete the remaining parts and create the connection again.");
            if (rec.Copies.Contains(part) && !HandEdits.IsPart(doc, rec, part)) { AboutCopy(doc, rec, part); return null; }
            return rec;
        }

        public static Result Edit(UIApplication uiapp)
        {
            var uidoc = uiapp.ActiveUIDocument; var doc = uidoc.Document;
            var mark = new Highlight(uidoc);
            try
            {
                var rec = PickConnection(uidoc);
                return rec == null ? Result.Cancelled : Edit(uidoc, rec, mark);   // null: a copy made with Revit
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message) + "\n\n" + Lang.T("Details are in") + " " + Log.PathName); return Result.Failed; }
            finally { mark.Dispose(); }
        }

        static Result Edit(UIDocument uidoc, ConnectionRecord rec, Highlight mark)
        {
            var doc = uidoc.Document;
            {
                if (!Registry.Types.TryGetValue(rec.Kind, out var type)) throw new OokException($"The plugin for '{rec.Kind}' is not installed.");
                var members = rec.Members.Select(doc.GetElement).ToList();
                if (members.Any(m => m == null)) throw new OokException("A member of this connection was deleted.");
                // corrected by hand: first what to do with it (Pavel 2026-12-24)
                var node = NodeTypes.Of(doc, rec); var hand = HandMode.Keep;
                if (node.Recs.Any(r => HandEdits.Pending(doc, r))) { mark.Show(node.Recs.SelectMany(r => r.Parts).Select(doc.GetElement)); return AskByHand(doc, node, mark); }
                if (HandEdits.Accepted(rec).Any)
                {
                    var td = new TaskDialog("Ook") { MainInstruction = (node.Type != "" ? node.Type + ": " : "") + Lang.T("this connection was corrected by hand"),
                        MainContent = Lang.T("The sizes window does not know these corrections") + " (" + HandEdits.Describe(new[] { HandEdits.Accepted(rec) }) + "). " + Lang.T("To correct it further, move or change its parts in Revit."), CommonButtons = TaskDialogCommonButtons.Cancel };
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Open the sizes without the corrections"), Lang.T("Nothing changes until you press Rebuild. Then the corrections made by hand are gone."));
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Delete connection"));
                    var a = td.Show();
                    if (a == TaskDialogResult.CommandLink2) { mark.Clear(); Remove(doc, type, rec); return Result.Succeeded; }
                    if (a != TaskDialogResult.CommandLink1) return Result.Cancelled;
                    hand = HandMode.Drop;
                }
                var ctx = AnalyzeBeside(doc, type, members, rec.Id);
                var host = MakeHost(doc, type, ctx);
                if (!string.IsNullOrEmpty(rec.Params.S(Templates.Key)) && !host.List.Any(t => t.Name == rec.Params.S(Templates.Key)))
                    rec.Params.Remove(Templates.Key); // its template was deleted
                mark.Show(type, ctx, members);
                var fields = type.Fields(doc, ctx);
                var same = SameAs(doc, rec, fields); same.RemoveAll(r => IsByHand(doc, r));
                // fields added to the subtype after this connection was built: their defaults
                if (fields.Any(f => f.Kind != FieldKind.Info && !rec.Params.ContainsKey(f.Key)))
                {
                    var def = host.Defaults();
                    foreach (var f in fields.Where(f => !rec.Params.ContainsKey(f.Key) && def.ContainsKey(f.Key))) rec.Params[f.Key] = def[f.Key];
                }
                OfferOthers(host, doc, type, ctx, () => Instead(doc, rec, members).fits);
                var pw = new ParamWindow(type, fields, rec.Params, v => type.Evaluate(ctx, v), true, host, same: node.Type == "" ? same.Count : 0, ctx: ctx);
                if (node.Type != "") pw.Title = node.Type + " · " + pw.Title;
                if (pw.ShowDialog() != true) return Result.Cancelled;
                if (pw.Result == ParamResult.Replace) return (pw.Go == null ? AskWhole(doc, rec, mark) : null) ?? Replace(doc, rec, members, same, mark, pw.Go);
                mark.Clear();
                if (pw.Result == ParamResult.Delete)
                {
                    Remove(doc, type, rec);
                    return Result.Succeeded;
                }
                if (pw.Result == ParamResult.Ok && pw.ApplyToSame)
                {
                    var p = pw.Values;
                    var tpl = host.List.FirstOrDefault(x => x.Name == p.S(Templates.Key));
                    if (tpl == null || pw.DiffersFromTemplate(tpl)) p.Remove(Templates.Key); // changed values: these connections leave the template
                    same.Insert(0, rec);
                    RebuildMany(doc, type, same, p);
                    return Result.Succeeded;
                }
                if (pw.Result == ParamResult.Ok)
                {
                    var tpl = host.List.FirstOrDefault(x => x.Name == pw.Values.S(Templates.Key));
                    bool changed = hand == HandMode.Drop || fields.Any(f => f.Kind != FieldKind.Info && !ParamWindow.Same(pw.Values.S(f.Key), rec.Params.S(f.Key)));
                    if (node.Type != "" && changed && (tpl == null || !pw.DiffersFromTemplate(tpl)))
                    {
                        var scope = AskScope(doc, node, rec); if (scope == null) return Result.Cancelled;
                        var (recs, whole) = scope.Value;
                        if (recs.Count > 1) { RebuildMany(doc, type, recs, pw.Values, hand, whole ? node.Type : null); return Result.Succeeded; }
                    }
                    return Commit(doc, type, members, pw, host, rec, mark, hand);
                }
                return Result.Succeeded;
            }
        }

        /// <summary>The other connections equal to this one: same subtype, same member types in the same order, same values.</summary>
        public static List<ConnectionRecord> SameAs(Document doc, ConnectionRecord rec, List<FieldDef> fields)
        {
            string Types(ConnectionRecord r) => string.Join("|", r.Members.Select(m => doc.GetElement(m) is Element e ? Ids.Value(e.GetTypeId()).ToString() : "deleted"));
            string types = Types(rec);
            var keys = fields.Where(f => f.Kind != FieldKind.Info && f.Inner == null).Select(f => f.Key).ToList();
            return ConnectionStore.All(doc).Where(r => r.Id != rec.Id && r.Kind == rec.Kind && Types(r) == types && !Types(r).Contains("deleted")
                && keys.All(k => ParamWindow.Same(r.Params.S(k), rec.Params.S(k)))).ToList();
        }

        /// <summary>Rebuilds connections of one subtype with the given values as one undo step. A connection whose checks fail
        /// stays as it is and is listed in the report. Stop keeps what is already rebuilt.</summary>
        public static string RebuildMany(Document doc, IConnectionType type, List<ConnectionRecord> recs, ParamSet p, HandMode hand = HandMode.Keep, string keep = null)
        {
            int done = 0; bool stopped = false; var skipped = new List<string>();
            using (var progress = Quiet ? null : new ProgressWindow(recs.Count, "Rebuilding connections"))
            using (var tg = new TransactionGroup(doc, "Ook: " + type.Title + " ×" + recs.Count))
            {
                tg.Start();
                Batch = true; BatchNotes.Clear();
                using (NodeTypes.Hold(doc, keep))
                try
                {
                    for (int i = 0; i < recs.Count; i++)
                    {
                        if (progress?.StopRequested == true) { stopped = true; break; }
                        progress?.Report(i, i + " / " + recs.Count);
                        var members = recs[i].Members.Select(doc.GetElement).ToList();
                        if (members.Any(m => m == null)) { skipped.Add(string.Join(" / ", recs[i].Members.Select(Ids.Value)) + ": " + Lang.T("A member of this connection was deleted.")); continue; }
                        try
                        {
                            if (hand != HandMode.Drop && IsByHand(doc, recs[i])) throw new OokException(ByHandText);
                            var q = new ParamSet(p);
                            var err = Check.Blocking(type.Evaluate(AnalyzeBeside(doc, type, members, recs[i].Id), q), q);
                            if (err != null) throw new OokException(err.Text);
                            Run(doc, type, members, q, recs[i], type.Title, hand);
                            done++;
                        }
                        catch (OokException ex) { skipped.Add(Pairs.Where(members) + ": " + Lang.T(ex.Message)); }
                        catch (Exception ex) { Log.Write(ex.ToString()); skipped.Add(Pairs.Where(members) + ": " + ex.Message); }
                    }
                }
                finally { Batch = false; }
                RefreshWelds(doc);
                tg.Assimilate();
            }
            return Report(Lang.T("Connections rebuilt") + ": " + done + " / " + recs.Count, stopped, skipped);
        }

        /// <summary>Weld symbols of the active view after many connections were built (inside the caller's undo group).</summary>
        public static void RefreshWelds(Document doc)
        {
            if (!Quiet) WeldSymbols.Refresh(doc, Views.Open(doc));
        }

        /// <summary>Report after work on many connections: result, places left as they were, notes.</summary>
        static string Report(string head, bool stopped, List<string> skipped)
        {
            var msg = head + (stopped ? "\n" + Lang.T("Stopped by the user, the rest is unchanged.") : "");
            if (skipped.Count > 0) msg += "\n\n" + Lang.T("Left unchanged") + ":\n" + string.Join("\n", skipped.Take(30)) + (skipped.Count > 30 ? "\n…" : "");
            var notes = BatchNotes.Distinct().Take(15).ToList(); BatchNotes.Clear();
            if (notes.Count > 0) msg += "\n\n" + Lang.T("Notes") + ":\n" + Lang.T(string.Join("\n", notes));
            Log.Write(msg);
            if (!Quiet) Msg.Info(msg);
            return msg;
        }

        /// <summary>Which subtypes can take the place of this connection. The members are read as they were before it was built
        /// (it is removed, analysed and put back by a rollback), so its cuts do not disturb the check.</summary>
        public static void FitsInstead(Document doc, ConnectionRecord rec, List<Element> members, List<IConnectionType> list,
            Dictionary<IConnectionType, object> ctxs, Dictionary<IConnectionType, string> reasons)
        {
            using (var tg = new TransactionGroup(doc, "Ook: check subtypes"))
            {
                tg.Start();
                try
                {
                    using (var t = new Transaction(doc, "Ook: check subtypes"))
                    {
                        Begin(t); Registry.Types[rec.Kind].Restore(doc, rec.Copy()); DeleteParts(doc, rec); Commit(t);
                    }
                    foreach (var ty in list)
                        try
                        {
                            if (members.Count > 2 && !(ty is IAllMembers)) throw new OokException("The connection joins several beams, this subtype joins only one.");
                            var c = ty.Analyze(doc, members);
                            if (members.Count > 2 && ((IAllMembers)ty).AllMembers(c).Count() != members.Count) throw new OokException("The connection joins several beams, this subtype joins only one.");
                            ctxs[ty] = c;
                        }
                        catch (OokException ex) { reasons[ty] = ex.Message; }
                }
                finally { tg.RollBack(); Warnings.Clear(); }
            }
        }

        /// <summary>All types of the category for the place of this connection: those that suit it, why the others do not, and notes.</summary>
        internal static (List<IConnectionType> list, Dictionary<IConnectionType, object> ctxs, Dictionary<IConnectionType, object> fits, Dictionary<IConnectionType, string> reasons, Dictionary<IConnectionType, string> notes) Instead(Document doc, ConnectionRecord rec, List<Element> members)
        {
            string cat = rec.Kind.Split('.')[0] + ".";
            var list = Registry.Types.Values.Where(x => x.Kind.StartsWith(cat, StringComparison.Ordinal)).ToList();
            var ctxs = new Dictionary<IConnectionType, object>(); var reasons = new Dictionary<IConnectionType, string>();
            FitsInstead(doc, rec, members, list.Where(x => x.Kind != rec.Kind).ToList(), ctxs, reasons);
            var beside = Built(doc, rec.Members[0], rec.Id); var notes = new Dictionary<IConnectionType, string>();
            foreach (var t in ctxs.Keys.ToList()) TellBeside(doc, t, ctxs[t], beside, reasons, notes);
            return (list, ctxs, ctxs.Where(kv => !reasons.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value), reasons, notes);
        }

        /// <summary>Edit → "Replace with another…": subtype window, dimensions window, then the old connection is removed, the members
        /// go back to their original state and the new one is built. Nothing changes until the last window is confirmed.
        /// go: the type is chosen already ("What can be done").</summary>
        static Result Replace(Document doc, ConnectionRecord rec, List<Element> members, List<ConnectionRecord> same, Highlight mark, IConnectionType go = null)
        {
            var (list, ctxs, fits, reasons, notes) = Instead(doc, rec, members);
            if (ctxs.Count == 0) throw new OokException("No other connection type fits these members.");
        choose:
            IConnectionType type;
            if (go != null && fits.ContainsKey(go)) type = go;
            else
            {
                var win = new SubtypeWindow(Lang.T("Replace connection") + " " + (Registry.Code(rec.Kind) ?? Lang.T(Registry.Types[rec.Kind].Title)), list, reasons, null, t => ctxs.TryGetValue(t, out var cx) ? cx : null, rec.Kind, notes: notes);
                if (win.ShowDialog() != true || win.Selected == null) return Result.Cancelled;
                type = win.Selected;
            }
            var ctx = ctxs[type];
            var host = MakeHost(doc, type, ctx); OfferOthers(host, doc, type, ctx, () => fits);
            mark.Show(type, ctx, members);
            var pw = new ParamWindow(type, type.Fields(doc, ctx), host.Defaults(), v => type.Evaluate(ctx, v), false, host, same: same.Count, replacing: true, ctx: ctx, back: true);
            if (pw.ShowDialog() == true && pw.Result == ParamResult.Back) { go = pw.Go; goto choose; }
            if (pw.Result != ParamResult.Ok) return Result.Cancelled;
            mark.Clear();
            // Auto values are taken from the members of each connection, the others are the same everywhere
            var tpl = host.List.FirstOrDefault(x => x.Name == pw.Values.S(Templates.Key));
            var rule = new ConnTemplate { Kind = type.Kind, Name = tpl != null && !pw.DiffersFromTemplate(tpl) ? tpl.Name : "", Values = pw.TemplateValues(), Auto = pw.AutoKeys };
            var recs = new List<ConnectionRecord> { rec };
            if (pw.ApplyToSame) recs.AddRange(same);
            var (done, skipped, stopped) = Manager.ReplaceRecords(doc, recs, type, rule, pw.Values.B(Check.ForceKey));
            if (recs.Count == 1 && done == 1 && BatchNotes.Count == 0) return Result.Succeeded; // one connection without notes: like a normal build, no message
            Report(Lang.T("Replaced") + ": " + done + " / " + recs.Count + "  →  " + (Registry.Code(type.Kind) is string code ? code + " · " : "") + Lang.T(type.Title), stopped, skipped);
            return done > 0 ? Result.Succeeded : Result.Cancelled;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class EditConnectionCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData c, ref string m, ElementSet e) => Flow.Edit(c.Application);
    }

    /// <summary>Revit warnings raised while building a connection (e.g. identical instances) are collected into Flow.Warnings and
    /// the log instead of interrupting with Revit's dialog; errors are left to Revit.</summary>
    public class WarningCollector : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
        {
            bool resolved = false;
            foreach (var f in fa.GetFailureMessages())
                if (f.GetSeverity() == FailureSeverity.Error && f.GetFailureDefinitionId() == BuiltInFailures.JoinElementsFailures.CannotKeepJoined
                    && f.HasResolutions() && f.GetNumberOfResolutions() > 0 && fa.GetAttemptedResolutionTypes(f).Count == 0)
                {
                    // a member that was cut or lengthened no longer meets an element its geometry was joined with (Join Geometry): Revit's own
                    // answer is Unjoin Elements, the elements themselves stay as they are
                    string who = string.Join(", ", f.GetFailingElementIds().Concat(f.GetAdditionalElementIds()).Distinct().Select(Ids.Value));
                    Log.Write($"Revit: {f.GetDescriptionText()} {who}: {f.GetCurrentResolutionType()} '{f.GetDefaultResolutionCaption()}'");
                    if (f.GetCurrentResolutionType() == FailureResolutionType.DeleteElements) continue;
                    fa.ResolveFailure(f); resolved = true;
                    string note = "Join Geometry was released, the elements no longer meet: " + who;
                    if (!Flow.Warnings.Contains(note)) Flow.Warnings.Add(note);
                }
                else if (f.GetSeverity() == FailureSeverity.Warning)
                {
                    var txt = f.GetDescriptionText();
                    Log.Write("Revit warning: " + txt);
                    if (!Flow.Warnings.Contains("Revit: " + txt)) Flow.Warnings.Add("Revit: " + txt);
                    fa.DeleteWarning(f);
                }
                else if (Flow.Quiet && f.GetSeverity() != FailureSeverity.None)
                {
                    // self test: an error must never open a Revit dialog (it blocks the file-triggered test): roll back instead
                    Log.Write("Revit error (self test, rolled back): " + f.GetDescriptionText());
                    return FailureProcessingResult.ProceedWithRollBack;
                }
            return resolved ? FailureProcessingResult.ProceedWithCommit : FailureProcessingResult.Continue;
        }
    }
}
