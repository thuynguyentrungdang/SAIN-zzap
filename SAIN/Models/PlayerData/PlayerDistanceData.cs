using SAIN.Components.PlayerComponentSpace;
using SAIN.Models.Direction;
using UnityEngine;

namespace SAIN.Models.PlayerData;

public sealed class PlayerDistanceData
{
    public PlayerDistanceData(PlayerComponent OtherPlayer) { }

    // Written by DirectionDataJob on the main thread, once per cycle.
    internal void Set(Vector3 position, in PairDirectionMath pair)
    {
        Position = position;
        Direction = new Vector3(pair.DirectionX, pair.DirectionY, pair.DirectionZ);
        DirectionNormal = new Vector3(pair.NormalX, pair.NormalY, pair.NormalZ);
        Distance = pair.Distance;
    }

    /// <summary>
    /// The Other Player's Position
    /// </summary>
    public Vector3 Position { get; private set; }

    /// <summary>
    /// Direction from the owner's position to the other player's position.
    /// </summary>
    public Vector3 Direction { get; private set; }

    /// <summary>
    /// Normalized Direction from the owner's position to the other player's position.
    /// </summary>
    public Vector3 DirectionNormal { get; private set; }

    /// <summary>
    /// Distance, in Meters, from The Owner to the Other Player.
    /// </summary>
    public float Distance { get; private set; }
}
