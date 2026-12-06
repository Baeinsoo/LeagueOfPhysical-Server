namespace LOP
{
    /// <summary>캡슐 뽑기와 아이템 줍기 규칙(서버).</summary>
    public static class KnockbackItemRoll
    {
        /// <summary>꽝 확률을 먼저 굴리고, 아니면 가중치대로 하나를 고른다. 꽝이면 None.</summary>
        public static KnockbackItemKind Roll(System.Random rng, KnockbackConfig config)
        {
            if (rng.NextDouble() < config.CapsuleEmptyChance)
            {
                return KnockbackItemKind.None;
            }
            int speed = System.Math.Max(0, config.ItemWeightSpeed);
            int range = System.Math.Max(0, config.ItemWeightRange);
            int ammo = System.Math.Max(0, config.ItemWeightAmmo);
            int oneUp = System.Math.Max(0, config.ItemWeightOneUp);
            int bomb = System.Math.Max(0, config.ItemWeightBomb);
            int total = speed + range + ammo + oneUp + bomb;
            if (total <= 0)
            {
                return KnockbackItemKind.None;
            }
            int pick = rng.Next(total);
            if ((pick -= speed) < 0) return KnockbackItemKind.Speed;
            if ((pick -= range) < 0) return KnockbackItemKind.Range;
            if ((pick -= ammo) < 0) return KnockbackItemKind.Ammo;
            if ((pick -= oneUp) < 0) return KnockbackItemKind.OneUp;
            return KnockbackItemKind.Bomb;
        }

        /// <summary>줍는 쪽이 받을 수 있나. 이미 최대인 스탯, 스킬 칸이 찬 스킬은 못 받는다(아이템은 남는다).</summary>
        public static bool CanTake(KnockbackLoadout loadout, KnockbackGun gun, KnockbackItemKind kind)
        {
            switch (kind)
            {
                case KnockbackItemKind.Speed: return loadout.SpeedLevel < KnockbackLoadout.MaxSpeedLevel;
                case KnockbackItemKind.Range: return loadout.RangeLevel < KnockbackLoadout.MaxRangeLevel;
                case KnockbackItemKind.Ammo: return loadout.AmmoBonus < KnockbackLoadout.MaxAmmoBonus;
                case KnockbackItemKind.OneUp:
                case KnockbackItemKind.Bomb: return loadout.SkillSlotFull(gun) == false;
                default: return false;
            }
        }

        public static void Apply(KnockbackLoadout loadout, KnockbackGun gun, KnockbackItemKind kind, KnockbackConfig config)
        {
            switch (kind)
            {
                case KnockbackItemKind.Speed: loadout.SpeedLevel++; break;
                case KnockbackItemKind.Range: loadout.RangeLevel++; break;
                case KnockbackItemKind.Ammo:
                    loadout.AmmoBonus++;
                    //  충전은 탄이 모자랄 때만 돈다 — 가득이던 칸이 늘면 한 발을 바로 채워 준다.
                    gun.Ammo = System.Math.Min(gun.Ammo + 1, config.AmmoMaxFor(loadout));
                    if (gun.Ammo >= config.AmmoMaxFor(loadout))
                    {
                        gun.NextReloadTick = long.MaxValue;
                    }
                    break;
                case KnockbackItemKind.OneUp: loadout.OneUp = true; break;
                case KnockbackItemKind.Bomb: gun.HasBomb = true; break;
            }
        }
    }
}
