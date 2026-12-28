using System.Collections.Generic;
using NUnit.Framework;

namespace LOP.Tests
{
    public class KnockbackItemRollTests
    {
        static readonly KnockbackConfig C = new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
            new List<MountedArcheryZoneStageConfig>(), itemsEnabled: 1);

        [Test]
        public void Roll_EmptyRate20Percent()
        {
            var rng = new System.Random(1234);
            var counts = new int[8];
            const int n = 10000;
            for (int i = 0; i < n; i++) counts[(int)KnockbackItemRoll.Roll(rng, C)]++;

            Assert.AreEqual(0.2, counts[0] / (double)n, 0.02, "꽝 비율");
            double filled = n - counts[0];
            //  가중치 35·35·12·12·12·12 = 118, 4(옛 되살아남)는 나오지 않는다
            Assert.AreEqual(0, counts[4]);
            Assert.AreEqual(35 / 118.0, counts[(int)KnockbackItemKind.Speed] / filled, 0.03);
            Assert.AreEqual(35 / 118.0, counts[(int)KnockbackItemKind.Range] / filled, 0.03);
            Assert.AreEqual(12 / 118.0, counts[(int)KnockbackItemKind.Ammo] / filled, 0.03);
            Assert.AreEqual(12 / 118.0, counts[(int)KnockbackItemKind.Bomb] / filled, 0.03);
            Assert.AreEqual(12 / 118.0, counts[(int)KnockbackItemKind.Spread] / filled, 0.03);
            Assert.AreEqual(12 / 118.0, counts[(int)KnockbackItemKind.Shield] / filled, 0.03);
        }

        [Test]
        public void 새_아이템_둘도_가중치대로_나온다()
        {
            var c = new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
                new List<MountedArcheryZoneStageConfig>(), itemsEnabled: 1, capsuleEmptyChance: 0f, itemWeightSpeed: 25, itemWeightRange: 25,
                itemWeightGlove: 35, itemWeightRapid: 12);
            var rng = new System.Random(77);
            var counts = new int[10];
            const int n = 10000;
            for (int i = 0; i < n; i++) counts[(int)KnockbackItemRoll.Roll(rng, c)]++;
            //  25·25·12·12·12·12·35·12 = 145
            Assert.AreEqual(35 / 145.0, counts[(int)KnockbackItemKind.Glove] / (double)n, 0.03);
            Assert.AreEqual(12 / 145.0, counts[(int)KnockbackItemKind.Rapid] / (double)n, 0.03);
            Assert.AreEqual(12 / 145.0, counts[(int)KnockbackItemKind.Shield] / (double)n, 0.03);
        }

        [Test]
        public void 왕주먹은_두_번까지_속사는_스킬_칸에()
        {
            var gun = new KnockbackGun(3);
            var l = new KnockbackLoadout();
            Assert.AreEqual(KnockbackTakeResult.Equipped, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Glove, C));
            Assert.AreEqual(KnockbackTakeResult.Equipped, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Glove, C));
            Assert.AreEqual(KnockbackTakeResult.ToGauge, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Glove, C));
            Assert.AreEqual(2, l.GloveLevel);
            Assert.AreEqual(KnockbackTakeResult.Equipped, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Rapid, C));
            Assert.AreEqual(KnockbackSkill.Rapid, gun.Skill);
            Assert.AreEqual(KnockbackTakeResult.ToGauge, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Bomb, C));
        }

        [Test]
        public void Roll_SameSeed_SameSequence()
        {
            var a = new System.Random(9);
            var b = new System.Random(9);
            for (int i = 0; i < 50; i++)
            {
                Assert.AreEqual(KnockbackItemRoll.Roll(a, C), KnockbackItemRoll.Roll(b, C));
            }
        }

        [Test]
        public void Take_MaxStat_ToGauge()
        {
            var gun = new KnockbackGun(3);
            var l = new KnockbackLoadout { SpeedLevel = KnockbackLoadout.MaxSpeedLevel, SuperGauge = 10 };
            Assert.AreEqual(KnockbackTakeResult.ToGauge, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Speed, C));
            Assert.AreEqual(KnockbackLoadout.MaxSpeedLevel, l.SpeedLevel);
            Assert.AreEqual(25, l.SuperGauge);

            Assert.AreEqual(KnockbackTakeResult.Equipped, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Range, C), "양성 대조");
            Assert.AreEqual(1, l.RangeLevel);
            Assert.AreEqual(25, l.SuperGauge, "장착하면 게이지는 그대로");
        }

        [Test]
        public void Take_SkillFull_KeepsSkill()
        {
            var gun = new KnockbackGun(3) { Skill = KnockbackSkill.Shield };
            var l = new KnockbackLoadout();
            Assert.AreEqual(KnockbackTakeResult.ToGauge, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Bomb, C));
            Assert.AreEqual(KnockbackSkill.Shield, gun.Skill);
            Assert.AreEqual(15, l.SuperGauge);

            gun.Skill = KnockbackSkill.None;
            Assert.AreEqual(KnockbackTakeResult.Equipped, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Spread, C));
            Assert.AreEqual(KnockbackSkill.Spread, gun.Skill);
        }

        [Test]
        public void Take_GaugeCapsAt100()
        {
            var gun = new KnockbackGun(3);
            var l = new KnockbackLoadout { AmmoBonus = KnockbackLoadout.MaxAmmoBonus, SuperGauge = 95 };
            Assert.AreEqual(KnockbackTakeResult.ToGauge, KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Ammo, C));
            Assert.AreEqual(100, l.SuperGauge);
        }

        [Test]
        public void Apply_Ammo_RaisesBonusAndFillsOneShot()
        {
            var gun = new KnockbackGun(3) { Ammo = 1, NextReloadTick = 500 };
            var l = new KnockbackLoadout();
            KnockbackItemRoll.Take(l, gun, KnockbackItemKind.Ammo, C);
            Assert.AreEqual(1, l.AmmoBonus);
            Assert.AreEqual(2, gun.Ammo);
            Assert.AreEqual(500L, gun.NextReloadTick, "아직 가득이 아니면 충전은 계속");

            var full = new KnockbackGun(3);
            var l2 = new KnockbackLoadout();
            KnockbackItemRoll.Take(l2, full, KnockbackItemKind.Ammo, C);
            Assert.AreEqual(4, full.Ammo, "가득이던 칸이 늘면 바로 한 발 채워진다");
            Assert.AreEqual(long.MaxValue, full.NextReloadTick);
        }
    }
}
