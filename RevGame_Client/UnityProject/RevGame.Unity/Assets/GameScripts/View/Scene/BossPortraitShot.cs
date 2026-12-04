using UnityEngine;

namespace RevGame.View
{
    /// <summary>远征主将的二维正交分镜。横纵偏移按主将取景半径计，Z 为景别，W 为镜头横滚角。</summary>
    internal static class BossPortraitShot
    {
        /// <summary>一处动作节拍的时间和取景，所有轨道使用同一个 0～1 的非缩放时钟。</summary>
        private readonly struct Key
        {
            /// <summary>该构图到达的归一化时刻。</summary>
            public readonly float Time;
            /// <summary>角色中心的横纵偏移、正交半径倍率和以度计的横滚。</summary>
            public readonly Vector4 Pose;
            /// <summary>此键是新镜头的第一帧；进入之前保持上一镜的尾构图。</summary>
            public readonly bool CutIn;

            /// <summary>同时记录机位、景别和倾角，让武器动作在镜头停顿时落下。</summary>
            public Key(float time, float x, float y, float zoom, float roll, bool cutIn = false)
            {
                Time = time;
                Pose = new Vector4(x, y, zoom, roll);
                CutIn = cutIn;
            }
        }

        /// <summary>入场按章独立分镜。固定机位之间的小间隔是重音，重复构图是给玩家看清角色的停顿。</summary>
        private static readonly Key[][] Entries =
        {
            // 星河全景沿星流进入，星迹擦镜切到剑尖，斩过镜头后反打披风与脸。
            new[] { new Key(0,.42f,.24f,1.53f,-4), new Key(.16f,.20f,.13f,1.27f,-8),
                new Key(.24f,-.55f,.49f,.56f,-15,true), new Key(.39f,-.28f,.21f,.66f,-6), new Key(.48f,.07f,.05f,.79f,4),
                new Key(.58f,.25f,-.11f,1.04f,8,true), new Key(.74f,.04f,.10f,.83f,1), new Key(1,0,0,1.03f,0) },
            // 太阳逆光建立空间，匹配到弓环；弦满时切到箭头对侧，冲击后留完整剪影。
            new[] { new Key(0,.53f,.32f,1.46f,1), new Key(.17f,.32f,.26f,1.19f,4),
                new Key(.25f,.36f,.11f,.61f,6,true), new Key(.40f,.42f,.11f,.58f,4), new Key(.52f,-.48f,.12f,.64f,-8,true),
                new Key(.61f,-.13f,-.02f,.95f,-3), new Key(.77f,.03f,.07f,.88f,0), new Key(1,0,0,1.06f,0) },
            // 先贴着水面看倒影。水线越过镜头后切到杖心，绕水眼半周，再切回岸上的全身。
            new[] { new Key(0,.04f,-.53f,1.37f,4), new Key(.16f,-.14f,-.42f,1.17f,8),
                new Key(.25f,-.42f,.40f,.67f,-12,true), new Key(.39f,-.48f,-.05f,.79f,-17), new Key(.51f,-.12f,-.27f,.90f,-5),
                new Key(.66f,.22f,.19f,.80f,9,true), new Key(.80f,.09f,.13f,.88f,3), new Key(1,.02f,.02f,1.03f,0) },
            // 先隔泥雾见低位剪影，刀背跟拍后以交刃遮镜；切入眼部，再从另一侧揭开沼泽。
            new[] { new Key(0,-.40f,-.33f,1.44f,-4), new Key(.13f,-.28f,-.36f,1.16f,-2),
                new Key(.21f,.50f,-.29f,.60f,12,true), new Key(.31f,.28f,-.25f,.61f,8), new Key(.43f,-.31f,.20f,.65f,-10,true),
                new Key(.56f,-.06f,.19f,.72f,-3), new Key(.73f,.22f,-.05f,1.10f,3,true), new Key(1,0,0,.99f,0) },
            // 极地地平线、盾脚、角冠三个高度。裂冰遮住切点，随后盾击让镜头短落一拍。
            new[] { new Key(0,.27f,.45f,1.56f,0), new Key(.16f,.12f,.35f,1.27f,0),
                new Key(.25f,-.35f,-.45f,.60f,-5,true), new Key(.43f,-.29f,.14f,.75f,-3), new Key(.57f,.11f,.34f,.74f,2,true),
                new Key(.65f,.02f,-.10f,.94f,-3), new Key(.77f,.01f,.06f,.95f,1), new Key(1,0,0,1.09f,0) },
            // 对称圣堂远景切彩窗投影，再近看杖心与叶冠，最后沿中轴缓慢退镜。
            new[] { new Key(0,0,.58f,1.58f,0), new Key(.12f,0,.31f,1.42f,0),
                new Key(.21f,.42f,.12f,.95f,8,true), new Key(.31f,.17f,.30f,.81f,5),
                new Key(.43f,-.43f,.40f,.57f,-3,true), new Key(.52f,-.31f,.51f,.69f,3),
                new Key(.67f,0,.14f,.85f,0,true), new Key(.81f,0,.05f,.91f,0), new Key(1,0,-.03f,1.12f,0) }
        };

        /// <summary>离场从完整主将出发，分别追随断刃、落箭、漩心、泥线、冰屑和杖心余光。</summary>
        private static readonly Key[][] Exits =
        {
            new[] { new Key(0,0,0,.99f,0), new Key(.20f,-.23f,.19f,.76f,4), new Key(.32f,.23f,-.13f,.72f,-6,true), new Key(.51f,-.28f,.30f,.87f,-10), new Key(.68f,.11f,.03f,1.35f,3,true), new Key(1,.04f,-.06f,1.42f,0) },
            new[] { new Key(0,0,0,1.02f,0), new Key(.23f,.18f,.07f,.79f,0), new Key(.34f,-.39f,.12f,.77f,5,true), new Key(.46f,-.29f,-.12f,.90f,0), new Key(.61f,.10f,-.25f,1.28f,-6,true), new Key(1,-.16f,-.28f,1.36f,-2) },
            new[] { new Key(0,0,0,1.01f,0), new Key(.23f,.21f,.08f,.84f,7), new Key(.34f,-.25f,-.28f,.79f,-12,true), new Key(.52f,.13f,-.25f,.97f,9), new Key(.68f,0,-.44f,1.34f,0,true), new Key(1,-.07f,-.16f,1.39f,0) },
            new[] { new Key(0,0,0,.98f,0), new Key(.20f,-.04f,.15f,.78f,-2), new Key(.30f,.26f,-.25f,.74f,8,true), new Key(.52f,-.12f,-.34f,.94f,-3), new Key(.66f,.04f,-.45f,1.25f,0,true), new Key(1,.07f,-.31f,1.30f,0) },
            new[] { new Key(0,0,0,1.04f,0), new Key(.24f,-.29f,.08f,.78f,-3), new Key(.36f,.20f,.27f,.72f,4,true), new Key(.50f,.09f,-.14f,.87f,5), new Key(.64f,-.17f,-.24f,1.32f,-3,true), new Key(1,.12f,-.20f,1.40f,0) },
            new[] { new Key(0,0,0,1.06f,0), new Key(.22f,.07f,.21f,.86f,2), new Key(.31f,.26f,-.25f,1.20f,5,true), new Key(.49f,.16f,.08f,1.02f,2), new Key(.61f,-.42f,.39f,.66f,-3,true), new Key(.82f,-.28f,.49f,.91f,-1), new Key(1,-.16f,.45f,1.28f,0) }
        };

        /// <summary>只为每章入场特写留出约三分之一秒的读画时间。动作和武器接光仍走原共用时钟。</summary>
        private static readonly float[] EntrySeconds = { 4.17f, 3.97f, 4.46f, 3.79f, 4.27f, 4.62f };

        /// <summary>根据章节取得正式入场时长，单位为真实秒。</summary>
        internal static float Duration(int chapter) => EntrySeconds[chapter - 1];

        /// <summary>六张原画中剑锋、箭头、水晶、交刃、盾沿和杖心的局部 UV，跟随精灵变换得出世界发射点。</summary>
        private static readonly Vector2[] WeaponAnchors =
        {
            new Vector2(.10f,.79f), new Vector2(.09f,.59f), new Vector2(.19f,.77f),
            new Vector2(.46f,.33f), new Vector2(.23f,.65f), new Vector2(.20f,.81f)
        };

        /// <summary>返回当前章节的武器挂点，零基数组不会跨章借用上次施法位置。</summary>
        internal static Vector2 Weapon(int chapter) => WeaponAnchors[chapter - 1];

        /// <summary>武器实际发力的分镜序号，与本章取景关键帧使用同一进度。</summary>
        private static readonly int[] ContactKeys = { 4, 4, 4, 4, 5, 5 };
        /// <summary>已由战斗场景登记的六个入场音色，从本章技能音效复用。</summary>
        private static readonly string[] EntryContacts = { "Boss_AstralShards", "Boss_SolarSpears", "Boss_TidalSurge", "Boss_HydraFangs", "Boss_IceFault", "Boss_HaloPulse" };
        /// <summary>各章材质瓦解的落点音色，声音随独立退场轨触发。</summary>
        private static readonly string[] ExitContacts = { "Boss_BlackHole", "Boss_EmberFan", "Boss_Maelstrom", "Boss_SwampMaw", "Boss_Avalanche", "Boss_Sanctuary" };

        /// <summary>分镜进入接触关键帧才提供声音别名；是否已经起播由本次演出自己记录。</summary>
        internal static string ContactAt(int chapter, bool exiting, float time)
        {
            int index = chapter - 1;
            Key key = exiting ? Exits[index][3] : Entries[index][ContactKeys[index]];
            return time < key.Time ? null : (exiting ? ExitContacts : EntryContacts)[index];
        }

        /// <summary>X 是当前实镜序号，Y 是遮镜强度，Z 是擦过画面的进度，W 是下一处或最近切点的编号。</summary>
        internal static Vector4 Montage(int chapter, bool exiting, float time)
        {
            Key[] track = (exiting ? Exits : Entries)[chapter - 1];
            int shot = 1, cut = 0, closest = 0;
            float distance = 2f;
            foreach (Key key in track)
            {
                if (!key.CutIn)
                {
                    continue;
                }
                cut++;
                float delta = time - key.Time;
                if (delta >= 0)
                {
                    shot++;
                }
                if (Mathf.Abs(delta) < Mathf.Abs(distance))
                {
                    distance = delta;
                    closest = cut;
                }
            }
            // 入场遮镜略多留几帧。退场仍使用自己原有的切换宽度。
            float halfWidth = exiting ? .055f : .061f;
            float mix = Mathf.Clamp01(1f - Mathf.Abs(distance) / halfWidth);
            return new Vector4(shot, mix * mix * (3f - 2f * mix), Mathf.Clamp01(.5f + distance / (2f * halfWidth)), closest);
        }

        /// <summary>同镜内插值到动作点。跨镜在编排时刻直接取新机位，两端不连成一段长推镜。</summary>
        internal static Vector4 Sample(int chapter, bool exiting, float time)
        {
            Key[] track = (exiting ? Exits : Entries)[chapter - 1];
            for (int i = 1; i < track.Length; i++)
            {
                if (time < track[i].Time)
                {
                    if (track[i].CutIn)
                    {
                        return track[i - 1].Pose;
                    }
                    float local = Mathf.InverseLerp(track[i - 1].Time, track[i].Time, time);
                    return Vector4.LerpUnclamped(track[i - 1].Pose, track[i].Pose, local * local * (3f - 2f * local));
                }
            }
            return track[track.Length - 1].Pose;
        }
    }
}
