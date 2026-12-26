using System;
using Ook.Steel.Core.UI;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.UI;

namespace Ook.Steel.Core
{
    /// <summary>Implemented once per connection plugin assembly (e.g. Beam to Column).</summary>
    public interface IOokPlugin { void Register(); }

    /// <summary>
    /// Entry point called from the pyRevit buttons. The DLLs are loaded from bytes, so files are never locked
    /// and a new version is picked up on the next click, without restarting Revit.
    /// </summary>
    public static class Loader
    {
        public static readonly Dictionary<string, Func<UIApplication, Result>> Commands = new Dictionary<string, Func<UIApplication, Result>>();

        public static void Run(UIApplication ui, string folder, string command)
        {
            EditWatch.Busy++;
            try { RunNow(ui, folder, command); }
            finally
            {
                EditWatch.Busy--; try { EditWatch.After(ui); } catch (Exception ex) { Log.Write("Edit watch: " + ex.Message); }
                if (EditWatch.Busy == 0) Geometry.Native.Release();
            }
        }

        static void RunNow(UIApplication ui, string folder, string command)
        {
            try
            {
                Init(folder);
                try { UI.Look.RevitHwnd = ui.MainWindowHandle; } catch { }
                try { if (CommandFile.DevMode(folder)) CommandFile.Ensure(folder); } catch (Exception ex) { Log.Write("Command watcher not started: " + ex.Message); }
                Lang.Init(ui.Application, folder, AppDomain.CurrentDomain.GetData("OokSteel.Locale") as string);
                try { EditWatch.Ensure(ui); } catch (Exception ex) { Log.Write("Edit watch not started: " + ex.Message); }
                if (command == "Watch") UI.RibbonLook.Watch(folder); else UI.RibbonLook.Apply(folder);
                if (command.StartsWith("SelfTestNodes ", StringComparison.Ordinal))   // only the subtypes a change touches (Pavel 2026-12-22)
                {
                    SelfTest.Nodes = new HashSet<string>(command.Substring(14).Split(',').Select(x => x.Trim()).Where(x => x.Length > 0)); SelfTest.IgnoreSelection = true;
                    try { SelfTest.Run(ui, false); } finally { SelfTest.Nodes = null; SelfTest.IgnoreSelection = false; }
                    return;
                }
                int sp = command.IndexOf(' ');
                if (sp > 0 && ArgCommands.TryGetValue(command.Substring(0, sp), out var fa)) { Families.FamilyCache.Prepare(ui.Application); fa(ui, command.Substring(sp + 1).Trim()); return; }
                if (sp < 0 && !Commands.ContainsKey(command) && ArgCommands.TryGetValue(command, out var plain)) { Families.FamilyCache.Prepare(ui.Application); plain(ui, ""); return; }
                if (InProject.Contains(command) && ui.ActiveUIDocument?.Document.IsFamilyDocument == true) { Msg.Info(Lang.T("Open a project: this tool does not work in the family editor.")); return; }
                if (InProject.Contains(command)) Installation.WarnCopies(folder);
                if (command != "Watch" && command != "FamilyCacheTest") Families.FamilyCache.Prepare(ui.Application);
                else if (command == "Watch") PrepareWhenIdle(ui);
                if (!Commands.TryGetValue(command, out var f)) { Msg.Info(Lang.T("Unknown command") + ": " + command); return; }
                f(ui);
            }
            catch (Exception ex) when (command == "Watch") { Log.Write(ex.ToString()); }   // at the start of Revit: no windows
            catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message)); }
        }

        /// <summary>After the installation (pyRevit reloads) or at the first start of a Revit version: the families are upgraded as soon as Revit is idle.</summary>
        static void PrepareWhenIdle(UIApplication ui)
        {
            if (!Families.FamilyCache.Missing()) return;
            EventHandler<Autodesk.Revit.UI.Events.IdlingEventArgs> once = null;
            once = (s, e) =>
            {
                ui.Idling -= once; EditWatch.Busy++;
                try { Families.FamilyCache.Prepare(ui.Application); } catch (Exception ex) { Log.Write("Family cache: " + ex); } finally { EditWatch.Busy--; }
            };
            ui.Idling += once;
        }

        /// <summary>The ribbon buttons: they work in a project only.</summary>
        static readonly HashSet<string> InProject = new HashSet<string> { "BeamColumn", "Dimensions", "DimensionType", "Edit", "Manager", "NodeViews", "SectionColors", "SelectNode", "UpdateWelds" };

        /// <summary>Commands with an argument after a space (developer tools, command file only).</summary>
        public static readonly Dictionary<string, Action<UIApplication, string>> ArgCommands = new Dictionary<string, Action<UIApplication, string>>();

        static bool _init;
        static void Init(string folder)
        {
            if (_init) return;
            _init = true;
            Log.SetFolder(folder);
            Installation.RemoveRetired(folder);
            ArgCommands["FixTest"] = FixTest.Run; Commands["Edit"] = Flow.Edit; Commands["SelectNode"] = Flow.SelectNode; Commands["TypesTest"] = TypesTest.Run;
            Commands["SelfTest"] = SelfTest.Run;
            Commands["Watch"] = ui => Result.Succeeded; // the watcher starts in Run for every command
            Commands["SelfTestFile"] = ui => { SelfTest.IgnoreSelection = true; try { return SelfTest.Run(ui, false); } finally { SelfTest.IgnoreSelection = false; } };
            Commands["SelfTestCaps"] = ui => { SelfTest.IgnoreSelection = true; SelfTest.Only = "BeamColumn.Cap"; try { return SelfTest.Run(ui, false); } finally { SelfTest.IgnoreSelection = false; SelfTest.Only = null; } }; // caps and the extra variants only
            Commands["SelfTestSlopes"] = ui => { SelfTest.IgnoreSelection = true; SelfTest.Only = "-"; try { return SelfTest.Run(ui, false); } finally { SelfTest.IgnoreSelection = false; SelfTest.Only = null; } }; // the extra variants only (sloped beams, cap tick)
            Commands["SelfTestSelected"] = ui => SelfTest.Run(ui, false);
            Commands["FamilyProbe"] = FamilyProbe.Run; Commands["BoltFamilyMake"] = FamilyProbe.Make; Commands["BoltFamilyDetail"] = Families.DetailLevels.Make; Commands["FamilyEnglish"] = Families.FamilyEnglish.Run;   // developer tools (command file only)
            Commands["UiShots"] = UI.UiShots.Run; Commands["UiSizes"] = UI.UiShots.Sizes; ArgCommands["UiFields"] = (ui, a) => UI.UiShots.Fields(ui, a); Commands["UiFields"] = ui => UI.UiShots.Fields(ui, ""); Commands["FamilyCacheIdle"] = ui => { Families.FamilyCache.Forget(); PrepareWhenIdle(ui); return Result.Succeeded; }; Commands["FamilyCacheShip"] = Families.FamilyCache.Ship; Commands["BreakLineFix"] = Families.BreakLineFix.Run; Commands["MarksTest"] = NodeViewsShot.MarksTest;  Commands["ScheduleProbe"] = ScheduleProbe.Run; Commands["SchedulesTest"] = Schedules.Test; Commands["RemoveTest"] = SelfTest.RemoveTest; Commands["SwitchTest"] = SelfTest.SwitchTest; Commands["EachTest"] = ui => SelfTest.EachTest(ui); Commands["SizeTest"] = SelfTest.SizeTest; Commands["CutterTest"] = Families.CutterFamily.Test; Commands["FamilyCacheTest"] = Families.FamilyCache.Test; Commands["NamesTest"] = NamesTest.Run; Commands["DimsTest"] = NodeViewsShot.Dims; Commands["ScheduleBaseMake"] = ScheduleBase.Make; Commands["Copies"] = ui => { Installation.WarnCopies(folder); return Result.Succeeded; };
            ArgCommands["FamilyEnglish"] = (ui, a) => Families.FamilyEnglish.Run(ui, a.Split(',')); ArgCommands["ComboTest"] = ComboTest.Run; ArgCommands["MassTest"] = MassTest.Run; ArgCommands["RecommendTest"] = ComboTest.Recommended; ArgCommands["PairTest"] = SelfTest.PairTest; ArgCommands["EachTest"] = (ui, a) => SelfTest.EachTest(ui, a); ArgCommands["NodeViewsShot"] = NodeViewsShot.Run; ArgCommands["WeldLineTest"] = (ui, a) => Families.WeldLineFamily.Test(ui, int.Parse(a));
            Commands["UpdateWelds"] = WeldSymbols.Command;
            Commands["NodeViews"] = NodeViews.Command;
            Commands["Dimensions"] = NodeViews.DimensionsCommand; Commands["DimensionType"] = NodeViews.DimensionTypeCommand;
            Commands["Manager"] = Manager.Run;
            Commands["Status"] = ui => Status.Command(ui.ActiveUIDocument);
            var asm = typeof(Loader).Assembly;
            foreach (var t in asm.GetTypes().Where(t => typeof(IOokPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface))
                ((IOokPlugin)Activator.CreateInstance(t)).Register();
            Log.Write($"Ook Steel {asm.GetName().Version} loaded from {folder}; commands: {string.Join(", ", Commands.Keys)}");
        }
    }
}
