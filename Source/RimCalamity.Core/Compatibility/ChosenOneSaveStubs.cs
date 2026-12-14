using Verse;

namespace RimCalamity
{
    // Empty shells so saves that serialized these components still load
    public sealed class ChosenOneMusicWatch : GameComponent
    {
        public ChosenOneMusicWatch(Game game) { }
    }

    public sealed class ChosenOneActionFx : MapComponent
    {
        public ChosenOneActionFx(Map map) : base(map) { }
    }
}
