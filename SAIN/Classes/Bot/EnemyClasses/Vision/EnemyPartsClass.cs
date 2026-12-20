using System.Collections.Generic;
using SAIN.Components.PlayerComponentSpace;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

public class EnemyPartsClass
{
    public EnemyPartsClass(PlayerComponent enemyPlayerComp)
    {
        CreatePartDatas(enemyPlayerComp);
        PartsArray = BuildPartsArray();
    }

    // Parts stay in Parts (aim code indexes it by EBodyPart); only parts with colliders are iterated/raycast, since
    // EnemyPartDataClass.GetCollider indexes Colliders[_index] and throws on an empty list.
    private EnemyPartDataClass[] BuildPartsArray()
    {
        int count = 0;
        foreach (EnemyPartDataClass part in Parts.Values)
        {
            if (part.Colliders != null && part.Colliders.Count > 0)
            {
                count++;
            }
        }
        EnemyPartDataClass[] array = new EnemyPartDataClass[count];
        int index = 0;
        foreach (EnemyPartDataClass part in Parts.Values)
        {
            if (part.Colliders != null && part.Colliders.Count > 0)
            {
                array[index++] = part;
            }
        }
        return array;
    }

    public bool CanBeSeen { get; private set; }

    public bool LineOfSight { get; private set; }

    public bool CanShoot { get; private set; }

    public Dictionary<EBodyPart, EnemyPartDataClass> Parts { get; } = [];

    public EnemyPartDataClass[] PartsArray { get; private set; }

    public void Update(float currentTime, float successPeriod)
    {
        CanBeSeen = false;
        LineOfSight = false;
        CanShoot = false;
        foreach (var part in PartsArray)
        {
            part.Update(currentTime, successPeriod);
            if (!CanShoot && part.CanShoot)
            {
                CanShoot = true;
            }

            if (!LineOfSight && part.LineOfSight)
            {
                LineOfSight = true;
            }

            if (!CanBeSeen && part.CanBeSeen)
            {
                CanBeSeen = true;
            }
        }
    }

    private void CreatePartDatas(PlayerComponent enemyPlayer)
    {
        var parts = enemyPlayer.BodyParts.Parts;
        foreach (var bodyPart in parts)
        {
            Parts.Add(bodyPart.Key, new EnemyPartDataClass(bodyPart.Key, bodyPart.Value.Transform, bodyPart.Value.Colliders));
        }
    }
}
