namespace LOP
{
    public enum KnockbackTakeResult { Equipped, ToGauge }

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
            int bomb = System.Math.Max(0, config.ItemWeightBomb);
            int spread = System.Math.Max(0, config.ItemWeightSpread);
            int shield = System.Math.Max(0, config.ItemWeightShield);
            int glove = System.Math.Max(0, config.ItemWeightGlove);
            int rapid = System.Math.Max(0, config.ItemWeightRapid);
            int total = speed + range + ammo + bomb + spread + shield + glove + rapid;
            if (total <= 0)
            {
                return KnockbackItemKind.None;
            }
            int pick = rng.Next(total);
            if ((pick -= speed) < 0) return KnockbackItemKind.Speed;
            if ((pick -= range) < 0) return KnockbackItemKind.Range;
            if ((pick -= ammo) < 0) return KnockbackItemKind.Ammo;
            if ((pick -= bomb) < 0) return KnockbackItemKind.Bomb;
            if ((pick -= spread) < 0) return KnockbackItemKind.Spread;
            if ((pick -= shield) < 0) return KnockbackItemKind.Shield;
            if ((pick -= glove) < 0) return KnockbackItemKind.Glove;
            return KnockbackItemKind.Rapid;
        }

        /// <summary>처음 떨어지는 캡슐. 꽝이 없고 속도·사거리만 나온다 — 첫 한 개의 운으로 화력이 갈리지 않게.</summary>
        public static KnockbackItemKind RollStarter(System.Random rng, KnockbackConfig config)
        {
            int speed = System.Math.Max(0, config.ItemWeightSpeed);
            int range = System.Math.Max(0, config.ItemWeightRange);
            if (speed + range <= 0)
            {
                return KnockbackItemKind.None;
            }
            return rng.Next(speed + range) < speed ? KnockbackItemKind.Speed : KnockbackItemKind.Range;
        }

        //  장착할 수 있나. 최대인 스탯, 찬 스킬 칸은 장착하지 못한다(그때는 게이지로 바뀐다).
        private static bool CanEquip(KnockbackLoadout loadout, KnockbackGun gun, KnockbackItemKind kind)
        {
            switch (kind)
            {
                case KnockbackItemKind.Speed: return loadout.SpeedLevel < KnockbackLoadout.MaxSpeedLevel;
                case KnockbackItemKind.Range: return loadout.RangeLevel < KnockbackLoadout.MaxRangeLevel;
                case KnockbackItemKind.Ammo: return loadout.AmmoBonus < KnockbackLoadout.MaxAmmoBonus;
                case KnockbackItemKind.Glove: return loadout.GloveLevel < KnockbackLoadout.MaxGloveLevel;
                case KnockbackItemKind.Bomb:
                case KnockbackItemKind.Spread:
                case KnockbackItemKind.Shield:
                case KnockbackItemKind.Rapid: return gun.Skill == KnockbackSkill.None;
                default: return false;
            }
        }

        /// <summary>아이템을 줍는다 — 늘 줍는다. 장착하지 못하면 필살기 게이지로 바꾼다(100 상한, 든 스킬은 그대로).</summary>
        public static KnockbackTakeResult Take(KnockbackLoadout loadout, KnockbackGun gun, KnockbackItemKind kind, KnockbackConfig config)
        {
            if (CanEquip(loadout, gun, kind) == false)
            {
                loadout.SuperGauge = System.Math.Min(KnockbackLoadout.MaxSuperGauge, loadout.SuperGauge + System.Math.Max(0, config.ItemOverflowGauge));
                return KnockbackTakeResult.ToGauge;
            }
            Equip(loadout, gun, kind, config);
            return KnockbackTakeResult.Equipped;
        }

        private static void Equip(KnockbackLoadout loadout, KnockbackGun gun, KnockbackItemKind kind, KnockbackConfig config)
        {
            switch (kind)
            {
                case KnockbackItemKind.Speed: loadout.SpeedLevel++; break;
                case KnockbackItemKind.Range: loadout.RangeLevel++; break;
                case KnockbackItemKind.Glove: loadout.GloveLevel++; break;
                case KnockbackItemKind.Ammo:
                    loadout.AmmoBonus++;
                    //  충전은 탄이 모자랄 때만 돈다 — 가득이던 칸이 늘면 한 발을 바로 채워 준다.
                    gun.Ammo = System.Math.Min(gun.Ammo + 1, config.AmmoMaxFor(loadout));
                    if (gun.Ammo >= config.AmmoMaxFor(loadout))
                    {
                        gun.NextReloadTick = long.MaxValue;
                    }
                    break;
                case KnockbackItemKind.Bomb:
                case KnockbackItemKind.Spread:
                case KnockbackItemKind.Shield:
                case KnockbackItemKind.Rapid: gun.Skill = KnockbackItemKinds.SkillOf(kind); break;
            }
        }
    }
}
