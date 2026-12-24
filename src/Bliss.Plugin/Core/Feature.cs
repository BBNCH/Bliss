namespace Bliss.Core
{
    public abstract class Feature
    {
        // Never rename
        public abstract string Id { get; }

        public virtual object Settings => null;

        public virtual void Init() { }
        public virtual void Update() { }
        public virtual void LateUpdate() { }
        public virtual void Draw2D() { }

        public virtual void OnSettingsLoaded() { }

        public virtual string MenuCard => null;

        public virtual int MenuOrder => 0;

        public virtual void DrawMenu(Bliss.Menu.Ui ui) { }

        public virtual void ListActive(System.Collections.Generic.List<string> into) { }
    }
}
