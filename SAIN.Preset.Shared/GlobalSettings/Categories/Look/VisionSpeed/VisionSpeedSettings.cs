using System.Collections.Generic;
using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.GlobalSettings.Categories.Look.VisionSpeed;

[DataContract]
public class VisionSpeedSettings : SAINSettingsBase<VisionSpeedSettings>, ISAINSettings
{
    [DataMember]
    public ElevationVisionSettings Elevation = new();

    [DataMember]
    public MovementVisibilitySettings Movement = new();

    [DataMember]
    public PartsVisibilitySettings PartsVisibility = new();

    [DataMember]
    public PeripheralVisionSettings Peripheral = new();

    [DataMember]
    public PoseVisibilitySettings Pose = new();

    [DataMember]
    public ThirdPartySettings ThirdParty = new();

    [DataMember]
    public LocalLightSettings LocalLight = new();

    public override void Init(List<ISAINSettings> list)
    {
        list.Add(this);
        list.Add(Elevation);
        list.Add(Movement);
        list.Add(PartsVisibility);
        list.Add(Peripheral);
        list.Add(Pose);
        list.Add(ThirdParty);
        list.Add(LocalLight);
    }
}

[DataContract]
public class LocalLightSettings : SAINSettingsBase<LocalLightSettings>, ISAINSettings
{
    [DataMember]
    public string Description =
        "COMET port. Bots notice a target slower when the target stands in shade / a dark spot, measured from the baked light probes, "
        + "the sun and nearby lamps at the target's eye. Only slows (never faster than normal), only beyond the minimum distance, "
        + "and is skipped whenever the time-of-day vision penalty already applies (so night is not penalised twice), "
        + "when the target uses a light, or the bot has night vision. "
        + "INCOMPATIBLE with the Ombarella mod: while Ombarella is installed this setting does nothing.";

    // Default OFF: new behaviour, untested in raids (user rule: behaviour-changing ports ship switchable and off).
    [DataMember]
    [Name("Local Light (shade) Detection")]
    [Description(
        "COMET port. Incompatible with Ombarella (does nothing while it is installed). Bots notice targets slower in shade or dark spots, up to the max factor below. Slows only, never faster. Skipped at night/dusk (the time-of-day penalty already applies), with a target light, or with bot night vision. Default OFF, not game-tested."
    )]
    public bool Enabled = false;

    [DataMember]
    [MinMax(1f, 2f, 100f)]
    [Advanced]
    public float SHADE_MAX_COEF = 1.35f;

    [DataMember]
    [MinMax(3f, 20f, 1f)]
    [Advanced]
    public float SHADE_MIN_DIST = 6f;

    [DataMember]
    [MinMax(10f, 100f, 1f)]
    [Advanced]
    public float SHADE_FULL_DIST = 30f;

    [DataMember]
    [MinMax(1f, 5f, 100f)]
    [Advanced]
    public float SHADE_RESULT_CAP = 3f;
}

[DataContract]
public class PeripheralVisionSettings : SAINSettingsBase<PeripheralVisionSettings>, ISAINSettings
{
    [DataMember]
    public string Description =
        "Adds additional vision speed reduction to targets in a bot's peripheral vision."
        + "Scales with the angle from their look direction.";

    [DataMember]
    public bool Enabled = true;

    [DataMember]
    [MinMax(5f, 60f, 1f)]
    [Advanced]
    public float PERIPHERAL_VISION_START_ANGLE = 30;

    [DataMember]
    [MinMax(1f, 3f, 100f)]
    [Advanced]
    public float PERIPHERAL_VISION_MAX_REDUCTION_COEF = 2f;
}

[DataContract]
public class ThirdPartySettings : SAINSettingsBase<ThirdPartySettings>, ISAINSettings
{
    [DataMember]
    public string Description =
        "When an enemy is a certain angle away from their active enemies last known position, "
        + "this will reduce their vision speed of that target up to the maximum set amount.";

    [DataMember]
    public bool Enabled = true;

    [DataMember]
    [MinMax(5f, 60f, 1f)]
    [Advanced]
    public float THIRDPARTY_VISION_START_ANGLE = 30;

    [DataMember]
    [MinMax(1f, 3f, 100f)]
    [Advanced]
    public float THIRDPARTY_VISION_MAX_COEF = 1.5f;
}

[DataContract]
public class PartsVisibilitySettings : SAINSettingsBase<PartsVisibilitySettings>, ISAINSettings
{
    [DataMember]
    public string Description =
        "Scales vision speed based on the number of body parts that are within line of sight to their enemy. "
        + "Only applies to Non-AI targets.";

    [DataMember]
    public bool Enabled = true;

    [DataMember]
    [MinMax(1f, 3f, 100f)]
    [Advanced]
    public float PARTS_VISIBLE_MAX_COEF = 2f;

    [DataMember]
    [MinMax(0.25f, 1f, 100f)]
    [Advanced]
    public float PARTS_VISIBLE_MIN_COEF = 0.9f;
}

[DataContract]
public class MovementVisibilitySettings : SAINSettingsBase<MovementVisibilitySettings>, ISAINSettings
{
    [DataMember]
    public string Description =
        "Scales vision speed based on the movement speed of their enemy. " + "Faster movement = faster vision speed.";

    [DataMember]
    public bool Enabled = true;

    [DataMember]
    [Name("Movement Vision Modifier")]
    [Description(
        "Bots will see moving players this much faster, at any range."
            + "Higher is slower speed, so 0.66 would result in bots spotting an enemy who is moving 0.66x faster. So if they usually would take 10 seconds to spot someone, it would instead take around 6.6 seconds."
    )]
    [MinMax(0.01f, 1f, 100f)]
    [Advanced]
    public float MOVEMENT_VISION_MULTIPLIER = 0.5f;
}

[DataContract]
public class PoseVisibilitySettings : SAINSettingsBase<PoseVisibilitySettings>, ISAINSettings
{
    [DataMember]
    public string Description = "Scales vision speed based on the pose of their enemy. " + "Only applies to Non-AI targets.";

    [DataMember]
    public bool Enabled = true;

    [DataMember]
    [MinMax(1f, 3f, 100f)]
    [Advanced]
    public float PRONE_VISION_SPEED_COEF = 1.75f;

    [DataMember]
    [MinMax(1f, 3f, 100f)]
    [Advanced]
    public float DUCK_VISION_SPEED_COEF = 1.25f;
}
