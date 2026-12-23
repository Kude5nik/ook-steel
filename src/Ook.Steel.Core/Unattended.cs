using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace Ook.Steel.Core
{
    /// <summary>While a self test runs nobody sits at the screen: a Revit message must not stop it. Warnings are dropped, errors roll the
    /// transaction back (also in transactions without their own handler), message boxes are cancelled. Everything goes to the log.</summary>
    public sealed class Unattended : IDisposable
    {
        readonly UIApplication _ui;

        public Unattended(UIApplication ui)
        {
            _ui = ui;
            ui.Application.FailuresProcessing += Failures;
            ui.DialogBoxShowing += Dialog;
        }

        static void Failures(object sender, FailuresProcessingEventArgs e)
        {
            try
            {
                var fa = e.GetFailuresAccessor(); bool error = false;
                foreach (var f in fa.GetFailureMessages())
                    if (f.GetSeverity() == FailureSeverity.Warning)
                    {
                        Log.Write($"Unattended, warning in '{fa.GetTransactionName()}': {f.GetDescriptionText()}"); fa.DeleteWarning(f);
                    }
                    else if (f.GetSeverity() != FailureSeverity.None)
                    {
                        error = true; Log.Write($"Unattended, error in '{fa.GetTransactionName()}', rolled back: {f.GetDescriptionText()}");
                    }
                if (!error) return;
                var o = fa.GetFailureHandlingOptions(); o.SetClearAfterRollback(true); fa.SetFailureHandlingOptions(o);
                e.SetProcessingResult(FailureProcessingResult.ProceedWithRollBack);
            }
            catch (Exception ex) { Log.Write("Unattended: " + ex.Message); }
        }

        static void Dialog(object sender, DialogBoxShowingEventArgs e)
        {
            try
            {
                string text = e is TaskDialogShowingEventArgs t ? t.Message : e is MessageBoxShowingEventArgs m ? m.Message : "";
                bool closed = e.OverrideResult((int)TaskDialogResult.Cancel);
                Log.Write($"Unattended, Revit message '{e.DialogId}' {(closed ? "cancelled" : "NOT closed")}: {text}");
            }
            catch (Exception ex) { Log.Write("Unattended: " + ex.Message); }
        }

        public void Dispose()
        {
            _ui.Application.FailuresProcessing -= Failures;
            _ui.DialogBoxShowing -= Dialog;
        }
    }
}
