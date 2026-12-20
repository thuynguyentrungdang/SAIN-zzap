using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.GlobalSettings.Categories.General;

[DataContract]
public class PerformanceSettings : SAINSettingsBase<PerformanceSettings>, ISAINSettings
{
    [DataMember]
    [Name("Performance Mode")]
    [Description(
        "Limits the cover finder to maximize performance. Reduces frequency on some raycasts. "
            + "If your PC is CPU limited, this might let you regain some frames lost while using SAIN. Can cause bots to take too long to find cover to go to."
    )]
    public bool PerformanceMode = false;

    [DataMember]
    [Name("Sim: Hide Old Bot Corpses Above (TEST preset only)")]
    [Description(
        "zzap fork, for long bot-vs-bot simulations: when more bot corpses than this lie on the map, the oldest ones (20s+) are hidden. "
            + "Only works in a preset whose name contains TEST. 0 = off. The raid journal's [Perf] line shows how many were hidden."
    )]
    [MinMax(0f, 200f, 1f)]
    public float SimCorpseLimit = 0f;

    [DataMember]
    [Name("Sim: Delete Instead Of Hide (TEST preset only)")]
    [Description(
        "zzap fork, experiment: corpses over the limit above are removed through EFT's own loot removal instead of just hidden (hiding keeps the body in memory). "
            + "Their loot is gone with them. Only works in a preset whose name contains TEST. Used to measure how much RAM the corpses themselves hold."
    )]
    public bool SimCorpseDelete = false;

    [DataMember]
    [Name("Sim: Also Clear All Old Corpses Every (minutes, TEST preset only)")]
    [Description(
        "zzap fork, for checking the corpse removal early: besides the limit above, every this many minutes of raid time all bot corpses "
            + "that have been dead 20s+ are hidden/deleted, however few there are. Only works in a preset whose name contains TEST. 0 = off."
    )]
    [MinMax(0f, 60f, 1f)]
    public float SimCorpseSweepMinutes = 0f;

    [DataMember]
    [Name("Free Corpse Blood Decal Textures")]
    [Description(
        "zzap fork: every character mesh that gets hit gets its own blood/bullet-hole texture (about 4 MB each) that EFT keeps until the raid ends, "
            + "corpses included - several GB in a raid with many deaths. On = once a character has been dead for the delay below, its blood marks "
            + "are removed and the texture goes back to EFT's pool for the next hit. Corpses themselves are not touched."
    )]
    public bool FreeCorpseDecals = true;

    [DataMember]
    [Name("Free Corpse Decals After (seconds)")]
    [Description("How long a character has to be dead before its blood/bullet-hole textures are freed.")]
    [MinMax(0f, 300f, 1f)]
    public float FreeCorpseDecalsDelay = 30f;

    [DataMember]
    [Name("Skip Combat Tactics Vs Far AI")]
    [Description(
        "SAIN-4.6 fork idea, off by default. On = the combat tactics (door tactics, reposition, squad combat) are skipped while a bot's enemy is another AI "
            + "and no human player is within the 'Far' range of Limit SAIN Function in AI vs AI. SAIN's plain decision logic runs instead. "
            + "Saves CPU on AI fights nobody can see; those fights play out less cleverly. Does nothing if all tactics are off."
    )]
    public bool SkipTacticsVsFarAI = false;

    [DataMember]
    [Name("Throttle Enemy Place Checks")]
    [Description(
        "SAIN-4.6 fork idea, off by default. Off = the last-known / last-heard place checks (distance + line of sight to each remembered enemy spot) run every frame. "
            + "On = at most about 8 times per second of real time. Saves CPU with many bots; the 'seen' / 'arrived' flags of remembered spots update up to 0.1 s later."
    )]
    public bool ThrottleEnemyPlaceChecks = false;

    [DataMember]
    [Name("Enemy Place Check Sees Full Distance")]
    [Description(
        "Bug fix, off by default because it changes behaviour. The line-of-sight test for remembered enemy spots only looked at the first metre between the bot's eyes "
            + "and the spot, so spots behind walls counted as visible and bots often 'saw' a spot they could not see. On = the whole way is checked, so such spots stay unvisited "
            + "and bots search them. Bots search more; costs a little more raycast work."
    )]
    public bool EnemyPlaceFullLengthRay = false;
}
