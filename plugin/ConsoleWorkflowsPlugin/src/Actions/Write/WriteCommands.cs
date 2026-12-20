namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Write keys as standalone actions. Logic: Keys/WriteKeys.cs (local Ollama only; results go to
    // the clipboard for review, never pasted or executed).
    public class WriteKeysCommand : SharedKeyCommand
    {
        public WriteKeysCommand()
            : base("Write keys", "Write",
                ("write.rewrite", "Rewrite selection (preset)"),
                ("write.summarize", "Summarize selection"),
                ("write.bullets", "Make bulleted list"),
                ("write.tpl.sow", "Open SOW template"),
                ("write.tpl.proposal", "Open Proposal template"),
                ("write.tpl.jobreq", "Open Job req template"),
                ("write.words", "Word count"),
                ("write.date", "Insert today's date"))
        {
        }
    }

    // Dialpad dial: choose the Rewrite preset. Press resets to Tighten.
    public class WritePresetAdjustment : PluginDynamicAdjustment
    {
        private Boolean _subscribed;

        public WritePresetAdjustment()
            : base("Write preset", "Turn to pick the Rewrite preset; press to reset", "Write", hasReset: true, DeviceType.All)
        {
        }

        private WriteService Svc
        {
            get
            {
                var svc = (this.Plugin as ConsoleWorkflowsPlugin)?.Hub?.Write;
                if (svc != null && !this._subscribed)
                {
                    this._subscribed = true;
                    svc.Changed += () => this.AdjustmentValueChanged();
                }
                return svc;
            }
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            this.Svc?.StepPreset(diff > 0 ? 1 : -1);    // one preset per detent, however fast you turn
            this.AdjustmentValueChanged();
        }

        protected override void RunCommand(String actionParameter)
        {
            this.Svc?.ResetPreset();
            this.AdjustmentValueChanged();
        }

        protected override String GetAdjustmentValue(String actionParameter) => this.Svc?.Preset.Name ?? "";
    }
}
