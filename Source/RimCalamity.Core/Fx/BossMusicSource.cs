using Verse;

namespace RimCalamity
{
    /// <summary>
    /// Implemented by an optional expansion's boss comp so the core HUD can ask which
    /// track the fight currently wants without referencing that expansion's assembly.
    /// Returning null means the comp has no opinion; the registration or legacy
    /// extension default then applies.
    /// </summary>
    public interface IBossMusicState
    {
        SongDef BossMusicFor(BossMusicDef registration, DefModExtension_OldGodKind extension);
    }
}
