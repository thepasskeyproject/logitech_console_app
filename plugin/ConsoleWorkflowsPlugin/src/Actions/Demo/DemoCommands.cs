namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Demo keys as standalone actions. Logic: Keys/DemoKeys.cs. Reset and the lab scenario run only
    // on a long press; their scripts must be in the manifest (else "not set up").
    public class DemoKeysCommand : SharedKeyCommand
    {
        public DemoKeysCommand()
            : base("Demo keys", "Demo",
                ("demo.presenter", "Presenter mode on/off"),
                ("demo-stack", "Launch demo stack"),
                ("demo-reset", "Reset demo (long press)"),
                ("scenario-ssh", "SSH lab scenario (long press, lab allowlist)"),
                ("demo-stop", "Stop scenario and clean up"),
                ("demo.dashboard", "Open demo dashboard"),
                ("demo.prev", "Previous demo step"),
                ("demo.next", "Next demo step"))
        {
        }
    }

    // Dialpad dial: step through slides / the demo timeline (one arrow key per detent).
    public class DemoStepAdjustment : PluginDynamicAdjustment
    {
        public DemoStepAdjustment()
            : base("Demo scrub", "Turn to step through slides or the demo timeline", "Demo", hasReset: false, DeviceType.All)
        {
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            var steps = Math.Clamp(Math.Abs(diff), 0, 5);   // a fast spin can't skip more than 5 steps
            for (var i = 0; i < steps; i++)
            {
                if (!InputSender.StepPresentation(diff > 0)) break;
            }
        }

        protected override String GetAdjustmentValue(String actionParameter) => "";
    }
}
