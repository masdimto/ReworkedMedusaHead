using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using TerrariaApi.Server;
using TShockAPI;

namespace MedusaHeadBuffPlugin
{
    [ApiVersion(2, 1)]
    public class MedusaHeadBuff : TerrariaPlugin
    {
        public override string Name => "MedusaHeadBuff";
        public override Version Version => new Version(1, 2, 1);
        public override string Author => "CustomPlugin";
        public override string Description => "Memberikan efek Confused, Stun (2 detik + 3 detik cooldown kebal), dan 1 kepulan VFX asap dodge pada musuh biasa yang terkena Medusa Head.";

        // Menyimpan <npcIndex, sisaTickStun>
        private Dictionary<int, int> petrifiedNpcs = new Dictionary<int, int>();
        // Menyimpan <npcIndex, sisaTickCooldownKebal>
        private Dictionary<int, int> stunImmunityCooldowns = new Dictionary<int, int>();

        // Daftar Mini-Boss yang kebal terhadap stun
        private static readonly HashSet<int> MiniBossTypes = new HashSet<int>
        {
            NPCID.DD2DarkMageT1,
            NPCID.DD2DarkMageT3,
            NPCID.DD2OgreT2,
            NPCID.DD2OgreT3,
            NPCID.DD2Betsy,
            NPCID.Mothron,
            NPCID.Paladin,
            NPCID.IceGolem,
            NPCID.SandElemental,
            NPCID.GoblinSummoner,
            NPCID.PirateShip,
            NPCID.MourningWood,
            NPCID.Pumpking,
            NPCID.Everscream,
            NPCID.SantaNK1,
            NPCID.IceQueen,
            NPCID.MartianSaucer,
            NPCID.MartianSaucerCore,
            NPCID.MartianSaucerTurret,
            NPCID.MartianSaucerCannon,
            NPCID.HeadlessHorseman,
            NPCID.BloodNautilus, // Dreadnautilus
            NPCID.WyvernHead,
            NPCID.WyvernBody,
            NPCID.WyvernBody2,
            NPCID.WyvernBody3,
            NPCID.WyvernLegs,
            NPCID.WyvernTail,
            NPCID.Mimic,
            NPCID.PresentMimic,
            NPCID.IceMimic,
            NPCID.BigMimicCorruption,
            NPCID.BigMimicCrimson,
            NPCID.BigMimicHallow,
            NPCID.BigMimicJungle
        };

        public MedusaHeadBuff(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.NpcStrike.Register(this, OnNpcStrike);
            ServerApi.Hooks.GameUpdate.Register(this, OnGameUpdate);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ServerApi.Hooks.NpcStrike.Deregister(this, OnNpcStrike);
                ServerApi.Hooks.GameUpdate.Deregister(this, OnGameUpdate);
            }
            base.Dispose(disposing);
        }

        private bool IsBossOrMiniBoss(NPC npc)
        {
            if (npc.boss || MiniBossTypes.Contains(npc.type))
                return true;

            // Cek segmen tubuh boss/mini-boss cacing
            if (npc.realLife >= 0 && npc.realLife < Main.maxNPCs && Main.npc[npc.realLife].active)
            {
                NPC head = Main.npc[npc.realLife];
                if (head.boss || MiniBossTypes.Contains(head.type))
                    return true;
            }

            return false;
        }

        // Memunculkan 1 kepulan efek visual asap dodge (Gore ID 61, 62, atau 63) di posisi musuh
        private void SpawnDodgeSmokeVfx(NPC npc)
        {
            int smokeGoreType = Main.rand.Next(61, 64);
            Vector2 spawnPos = npc.Center - new Vector2(16f, 16f);
            Vector2 velocity = new Vector2(Main.rand.Next(-10, 11) * 0.1f, Main.rand.Next(-10, 11) * 0.1f);

            int goreIdx = Gore.NewGore(spawnPos, velocity, smokeGoreType, 1f);
            if (goreIdx >= 0 && goreIdx < Main.maxGore)
            {
                NetMessage.SendData((int)PacketTypes.CreateGore, -1, -1, null, goreIdx);
            }
        }

        private void OnNpcStrike(NpcStrikeEventArgs args)
        {
            if (args.Handled || args.Player == null || args.Npc == null || !args.Npc.active)
                return;

            // Cek apakah pemain sedang memegang Medusa Head
            if (args.Player.HeldItem != null && args.Player.HeldItem.type == ItemID.MedusaHead)
            {
                // Abaikan Boss dan Mini-Boss
                if (IsBossOrMiniBoss(args.Npc))
                    return;

                int npcIdx = args.Npc.whoAmI;

                // Debuff Confused selama 4 detik (240 ticks)
                args.Npc.AddBuff(BuffID.Confused, 240);

                // Cek apakah musuh sedang dalam status Stun atau Cooldown kebal stun
                if (!petrifiedNpcs.ContainsKey(npcIdx) && !stunImmunityCooldowns.ContainsKey(npcIdx))
                {
                    // Stun / Membatu selama 2 detik (120 ticks)
                    petrifiedNpcs[npcIdx] = 120;

                    // Munculkan 1 kepulan VFX asap dodge saat musuh pertama kali kena stun
                    SpawnDodgeSmokeVfx(args.Npc);
                }
            }
        }

        private void OnGameUpdate(EventArgs args)
        {
            // 1. Proses Stun aktif
            if (petrifiedNpcs.Count > 0)
            {
                var stunKeys = new List<int>(petrifiedNpcs.Keys);
                foreach (int npcIdx in stunKeys)
                {
                    if (npcIdx < 0 || npcIdx >= Main.maxNPCs || !Main.npc[npcIdx].active)
                    {
                        petrifiedNpcs.Remove(npcIdx);
                        continue;
                    }

                    NPC targetNpc = Main.npc[npcIdx];
                    targetNpc.velocity = Vector2.Zero;
                    NetMessage.SendData((int)PacketTypes.NpcUpdate, -1, -1, null, npcIdx);

                    petrifiedNpcs[npcIdx]--;
                    if (petrifiedNpcs[npcIdx] <= 0)
                    {
                        petrifiedNpcs.Remove(npcIdx);
                        // Beri cooldown kebal stun selama 3 detik (180 ticks) setelah stun selesai
                        stunImmunityCooldowns[npcIdx] = 180;
                    }
                }
            }

            // 2. Proses Cooldown kebal stun
            if (stunImmunityCooldowns.Count > 0)
            {
                var cdKeys = new List<int>(stunImmunityCooldowns.Keys);
                foreach (int npcIdx in cdKeys)
                {
                    if (npcIdx < 0 || npcIdx >= Main.maxNPCs || !Main.npc[npcIdx].active)
                    {
                        stunImmunityCooldowns.Remove(npcIdx);
                        continue;
                    }

                    stunImmunityCooldowns[npcIdx]--;
                    if (stunImmunityCooldowns[npcIdx] <= 0)
                    {
                        stunImmunityCooldowns.Remove(npcIdx);
                    }
                }
            }
        }
    }
}
