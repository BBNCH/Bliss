using Bliss.Core;
using Bliss.Render;

namespace Bliss.Features.World
{
    [Phase(10)]
    public sealed class ScreenEffectsFeature : Feature
    {
        public sealed class Config
        {
            public ScreenFlip Flip = ScreenFlip.Auto;
        }

        private readonly Config _cfg = new Config();
        public override string Id => "screeneffects";
        public override object Settings => _cfg;

        public override string MenuCard => Menu.MenuSystem.ConfigurationCard;
        public override int MenuOrder => 5;

        public override void Init() => ScreenPasses.Install();

        public override void Update() => ScreenPasses.Flip = _cfg.Flip;

        public override void DrawMenu(Menu.Ui ui)
        {
            ui.Separator();
            ui.Tip("Leave on Auto unless sky or filter effects turn the picture upside down");
            ui.Enum("Flip screen effects", ref _cfg.Flip);
        }
    }
}
