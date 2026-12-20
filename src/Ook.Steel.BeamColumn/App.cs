using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core;

namespace Ook.Steel.BeamColumn
{
    public class App : IExternalApplication
    {
        public static readonly IConnectionType[] Types = { new FinPlateToFlange() };

        public Result OnStartup(UIControlledApplication app)
        {
            foreach (var t in Types) Registry.Add(t);
            var panel = Ribbon.Panel(app);
            Ribbon.AddButton(panel, "OokSteelBeamColumn", "Beam to\nColumn", typeof(App).Assembly.Location, typeof(CreateCommand).FullName,
                Types[0].Preview, "Create a beam-to-column connection: pick the type, then the column and the beam.");
            Ribbon.AddEdit(panel);
            return Result.Succeeded;
        }
        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;
    }

    [Transaction(TransactionMode.Manual)]
    public class CreateCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData c, ref string m, ElementSet e) => Flow.Create(c.Application, "Beam to Column", App.Types);
    }
}
