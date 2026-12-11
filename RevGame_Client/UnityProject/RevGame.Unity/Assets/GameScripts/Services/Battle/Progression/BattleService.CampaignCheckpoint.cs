using System;
using System.Collections.Generic;
using System.IO;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;

namespace RevGame.Services
{
    /// <summary>复现一个刚准备好的远征回合所需的值。只保存开局事实，画面、AI、回合时钟由正常入口重建。</summary>
    [Serializable]
    internal sealed class CampaignRoundCheckpoint
    {
        /// <summary>章节的配置编号。</summary>
        public int chapter;
        /// <summary>恢复后重新备战的回合编号。</summary>
        public int round;
        /// <summary>下一颗棋的编号下界，已经离场的身份也不会被新棋误用。</summary>
        public int nextPieceId;
        /// <summary>本章已计分与准备期可花积分各自的余额。永久积分仍由独立服务持有。</summary>
        public long chapterScore, combatScore;
        /// <summary>本次连续挑战的长期攻击与攻速加成，零为无加成。</summary>
        public float attackBonus, speedBonus;
        /// <summary>长期额外气、尚未使用的眼位石和奖励池使用的开局次数。</summary>
        public int libertyBonus, eyeStones, campaignsStarted;
        /// <summary>本回合随机支援是否已经在开局时安排。</summary>
        public bool eventScheduled;
        /// <summary>Boss 开局吞噬了多少棋子。恢复的是吞噬完成后的盘面。</summary>
        public int swallowed;
        /// <summary>由正常布阵生成的敌阵说明。</summary>
        public string enemyFormation;
        /// <summary>有序保留双方开局棋子。顺序影响后续同类棋升星和敌方出手。</summary>
        public Pawn[] players, enemies;
        /// <summary>本回合原顺序的完整手牌。重新进入时发给 UI 新的操作编号。</summary>
        public Card[] hand;
        /// <summary>本次挑战已经获得的棋种，与现有局外棋种合并。</summary>
        public PieceKind[] unlockedKinds;
        /// <summary>各棋种成功落牌数，决定之后哪次落子触发升级。</summary>
        public Pair[] playedPairs;

        /// <summary>棋子的持久身份、站位、生命和残局行动进度。不持有任何棋盘或资源引用。</summary>
        [Serializable]
        internal sealed class Pawn
        {
            /// <summary>本局棋子身份与实际占格边长，坐标为左下角的零基格。</summary>
            public int id, x, y, size;
            /// <summary>已经应用关卡成长后的实际血量，整数伤势不会被重新发牌时治愈。</summary>
            public int hp, maxHp;
            /// <summary>从当前配置还原图鉴定义所用的棋种。</summary>
            public PieceKind kind;
            /// <summary>该棋子已成长到的星级。</summary>
            public StarTier star;
            /// <summary>独立于图鉴的攻击比例和上一轮留下的行动进度。</summary>
            public float attackScale, actionProgress;
            /// <summary>本回合允许首次移动的战斗秒数。驻眼重弩可能从非零值起步。</summary>
            public float nextMoveAt;
            /// <summary>区分未占格的存活棋、首领、主将和已用的驻眼复活资格。</summary>
            public bool placed, boss, king, eyeReviveUsed;
            /// <summary>是否需要恢复原格的驻眼来源标记。最新气眼仍由棋盘计算。</summary>
            public bool eyeOrigin;
        }

        /// <summary>原顺序的备战手牌内容。UI 身份由手牌模型重新分配。</summary>
        [Serializable]
        internal struct Card
        {
            /// <summary>本槽棋种。</summary>
            public PieceKind kind;
            /// <summary>本槽星级。</summary>
            public StarTier star;
        }

        /// <summary>本次挑战中用于同类棋升级的一项计数。</summary>
        [Serializable]
        internal struct Pair
        {
            /// <summary>累计的棋种。</summary>
            public PieceKind kind;
            /// <summary>该棋种的成功落牌数。</summary>
            public int count;
        }
    }

    /// <summary>远征回合快照的业务校验、摘取与回填，文件读写在场景流程一侧。</summary>
    public sealed partial class BattleService
    {
        /// <summary>重启时从已持久化的真实通关位图恢复选关许可。续档槽本身不授予解锁。</summary>
        internal void RestoreCampaignUnlocks(int cleared)
        {
            for (int chapter = 1; chapter < Consts.ChapterCount; chapter++)
            {
                if ((cleared & (1 << (chapter - 1))) != 0)
                {
                    UnlockedChapter = Math.Max(UnlockedChapter, chapter + 1);
                }
            }
        }

        /// <summary>仅在新回合交付时复制原阵容与手牌。当回合中的部署或打斗已开始时不能冒充开局。</summary>
        internal CampaignRoundCheckpoint CaptureCampaignRound()
        {
            if (Phase != GamePhase.Prepare || Round < 1 || _preparationElapsed != 0f ||
                _cardsPlayedThisRound != 0 || Hand.Count != Consts.MaxCardsPerRound)
            {
                throw new InvalidOperationException("只能从完整的回合开局建立远征存档");
            }
            var data = new CampaignRoundCheckpoint
            {
                chapter = Chapter, round = Round, nextPieceId = _nextPieceId,
                chapterScore = ChapterScore, combatScore = CombatScore,
                attackBonus = _attackBonus, speedBonus = _speedBonus,
                libertyBonus = _libertyBonus, eyeStones = EyeStones, campaignsStarted = _campaignsStarted,
                eventScheduled = _eventScheduled, swallowed = LastBossSwallowedCount, enemyFormation = EnemyFormation,
                players = CaptureCampaignPawns(_playerPieces), enemies = CaptureCampaignPawns(_enemyPieces),
                hand = new CampaignRoundCheckpoint.Card[Hand.Count],
                unlockedKinds = new PieceKind[_unlockedKinds.Count],
                playedPairs = new CampaignRoundCheckpoint.Pair[_playedPairs.Count]
            };
            for (int i = 0; i < Hand.Count; i++)
            {
                data.hand[i] = new CampaignRoundCheckpoint.Card { kind = Hand[i].Kind, star = Hand[i].Star };
            }
            _unlockedKinds.CopyTo(data.unlockedKinds);
            int pair = 0;
            foreach (var item in _playedPairs)
            {
                data.playedPairs[pair++] = new CampaignRoundCheckpoint.Pair { kind = item.Key, count = item.Value };
            }
            return data;
        }

        /// <summary>以原始顺序摘取存活名册；未占格成员仍记录其状态，避免存取改变后续布阵。</summary>
        private CampaignRoundCheckpoint.Pawn[] CaptureCampaignPawns(List<Piece> roster)
        {
            var result = new List<CampaignRoundCheckpoint.Pawn>(roster.Count);
            foreach (Piece p in roster)
            {
                if (!p.IsAlive)
                {
                    continue;
                }
                Cell cell = _board.GetCell(p.Pos);
                bool placed = cell?.Occupant == p;
                result.Add(new CampaignRoundCheckpoint.Pawn
                {
                    id = p.Id, x = p.Pos.X, y = p.Pos.Y, size = p.Size, kind = p.Def.Kind, star = p.Def.Star,
                    hp = p.Hp, maxHp = p.MaxHp, attackScale = p.AttackScale, actionProgress = p.ActionProgress, nextMoveAt = p.NextMoveAt,
                    placed = placed, boss = p.IsBoss, king = p.IsKing, eyeReviveUsed = p.EyeReviveUsed,
                    eyeOrigin = placed && cell.EyeGarrisonId == p.Id
                });
            }
            return result.ToArray();
        }

        /// <summary>读档和文件备份共用的只读校验。非法的盘面、手牌或规则边界不能进入真实战斗。</summary>
        internal static void ValidateCampaignRound(CampaignRoundCheckpoint data)
        {
            PrepareCampaignRound(data, out _, out _);
        }

        /// <summary>先试装棋盘，再同步替换战斗模型。保留局外历史积分和已获得的解锁，开局视图按正常事件重建。</summary>
        internal bool RestoreCampaignRound(CampaignRoundCheckpoint data)
        {
            RoundDef round;
            List<Piece> players;
            List<Piece> enemies;
            try
            {
                round = PrepareCampaignRound(data, out players, out enemies);
            }
            catch (InvalidDataException error)
            {
                return Reject(error.Message);
            }
            if (data.chapter > UnlockedChapter)
            {
                return Reject("要续玩的章节尚未解锁");
            }

            ClearEnemies();
            _board.Reset();
            _playerPieces.Clear();
            _rewards.Clear();
            _rewardCard = null;
            _finished = false;
            _campaignsStarted = Math.Max(_campaignsStarted, data.campaignsStarted);
            _attackBonus = data.attackBonus;
            _speedBonus = data.speedBonus;
            _libertyBonus = data.libertyBonus;
            EyeStones = data.eyeStones;
            _playedPairs.Clear();
            foreach (var item in data.playedPairs)
            {
                _playedPairs.Add(item.kind, item.count);
            }
            foreach (PieceKind kind in data.unlockedKinds)
            {
                _unlockedKinds.Add(kind);
            }

            ResetRoundState(data.chapter, data.round, round.IsBoss);
            ChapterScore = data.chapterScore;
            CombatScore = data.combatScore;
            _eventScheduled = data.eventScheduled;
            LastBossSwallowedCount = data.swallowed;
            EnemyFormation = data.enemyFormation ?? string.Empty;
            _nextPieceId = Math.Max(_nextPieceId, data.nextPieceId);

            // 预检已确认两席占格。玩家先入盘，敌阵仍走现有提交入口，重建首领和普通敌棋状态机。
            for (int i = 0; i < players.Count; i++)
            {
                Piece piece = players[i];
                _playerPieces.Add(piece);
                if (data.players[i].placed)
                {
                    _board.Place(piece, piece.Pos, respectEnemyEyes: false);
                }
            }
            CommitEnemyFormation(enemies);
            RestoreEyeOrigins(data.players);
            RestoreEyeOrigins(data.enemies);

            _hand.Clear();
            foreach (var item in data.hand)
            {
                _hand.Add(item.kind, item.star);
            }
            RevEvent.DispatchEvent(Events.HandChanged);
            RevEvent.DispatchEvent(Events.ProgressChanged);
            PublishRoundPreparation();
            return true;
        }

        /// <summary>恢复仅服务于真实占格的眼位来源，随后公共准备态入口会重新计算气眼和光环。</summary>
        private void RestoreEyeOrigins(CampaignRoundCheckpoint.Pawn[] roster)
        {
            foreach (var item in roster)
            {
                if (item.placed)
                {
                    _board.GetCell(new BoardPos(item.x, item.y)).EyeGarrisonId = item.eyeOrigin ? item.id : 0;
                }
            }
        }

        /// <summary>在隔离棋盘中验证当前配置仍能承载完整存档，返回未占用真实棋盘的两方棋子。</summary>
        private static RoundDef PrepareCampaignRound(CampaignRoundCheckpoint data, out List<Piece> players, out List<Piece> enemies)
        {
            if (data == null || data.chapter < 1 || data.chapter > Consts.ChapterCount || data.round < 1)
            {
                throw new InvalidDataException("远征存档中的章节回合无效");
            }
            RoundDef round = LevelCatalog.GetRound(data.chapter, data.round);
            if (round == null || data.players == null || data.enemies == null || data.enemies.Length == 0 ||
                data.players.Length + data.enemies.Length > Consts.BoardSize * Consts.BoardSize ||
                data.hand == null || data.hand.Length != Consts.MaxCardsPerRound ||
                data.unlockedKinds == null || data.unlockedKinds.Length == 0 || data.playedPairs == null ||
                data.nextPieceId <= 0 || data.nextPieceId == int.MaxValue || data.chapterScore < 0 || data.combatScore < 0 ||
                data.campaignsStarted < 1 || data.libertyBonus < 0 || data.eyeStones < 0 || data.swallowed < 0 ||
                !CampaignNumberValid(data.attackBonus) || !CampaignNumberValid(data.speedBonus))
            {
                throw new InvalidDataException("远征存档缺少开局阵容、手牌或有效的成长值");
            }
            var kinds = new HashSet<PieceKind>();
            foreach (PieceKind kind in data.unlockedKinds)
            {
                if (!Enum.IsDefined(typeof(PieceKind), kind) || !kinds.Add(kind))
                {
                    throw new InvalidDataException("远征存档的棋种解锁记录无效");
                }
            }
            var pairKinds = new HashSet<PieceKind>();
            foreach (var pair in data.playedPairs)
            {
                if (!Enum.IsDefined(typeof(PieceKind), pair.kind) || pair.count < 1 ||
                    pair.count == int.MaxValue || !pairKinds.Add(pair.kind))
                {
                    throw new InvalidDataException("远征存档的升星计数无效");
                }
            }
            foreach (var card in data.hand)
            {
                CampaignPieceDefinition(card.kind, card.star);
            }
            var board = new BoardModel(Consts.BoardSize);
            var ids = new HashSet<int>();
            players = PrepareCampaignPawns(data.players, GameSide.Player, board, ids, data.nextPieceId);
            enemies = PrepareCampaignPawns(data.enemies, GameSide.Enemy, board, ids, data.nextPieceId);
            if (enemies.Exists(piece => piece.IsKing != piece.IsBoss) ||
                enemies.FindAll(piece => piece.IsKing).Count != (round.IsBoss ? 1 : 0))
            {
                throw new InvalidDataException("远征存档的主将与回合配置不符");
            }
            board.Reset();
            return round;
        }

        /// <summary>由图鉴和整数生命重建一方棋子，校验编号、阵营身份和整块占格。</summary>
        private static List<Piece> PrepareCampaignPawns(CampaignRoundCheckpoint.Pawn[] roster, GameSide side,
            BoardModel board, HashSet<int> ids, int nextId)
        {
            var result = new List<Piece>(roster.Length);
            foreach (var item in roster)
            {
                if (item == null || item.id <= 0 || item.id >= nextId || !ids.Add(item.id) ||
                    item.size < 1 || item.size > Consts.BoardSize || item.hp < 1 || item.hp > item.maxHp ||
                    !CampaignNumberValid(item.attackScale) || item.attackScale == 0f ||
                    !CampaignNumberValid(item.actionProgress) || !CampaignNumberValid(item.nextMoveAt) ||
                    (side == GameSide.Player && (item.boss || item.king)) ||
                    (side == GameSide.Enemy && !item.placed))
                {
                    throw new InvalidDataException("远征存档的棋子编号、生命或阵营无效");
                }
                var pos = new BoardPos(item.x, item.y);
                PieceDef def = CampaignPieceDefinition(item.kind, item.star);
                var piece = new Piece(item.id, def, side, item.size, item.boss, item.king, attackScale: item.attackScale);
                piece.RestoreDetachedVitals(item.maxHp, item.hp, item.eyeReviveUsed);
                piece.Pos = pos;
                piece.ActionProgress = item.actionProgress;
                piece.NextMoveAt = item.nextMoveAt;
                if (!pos.IsInside(Consts.BoardSize) || (item.placed && !board.Place(piece, pos, respectEnemyEyes: false)))
                {
                    throw new InvalidDataException("远征存档中的棋子超出棋盘或占格相互覆盖");
                }
                result.Add(piece);
            }
            return result;
        }

        /// <summary>明确拒绝失效棋种或星级，不能悄悄换成图鉴中的其它棋子。</summary>
        private static PieceDef CampaignPieceDefinition(PieceKind kind, StarTier star)
        {
            if (!Enum.IsDefined(typeof(PieceKind), kind) || !Enum.IsDefined(typeof(StarTier), star))
            {
                throw new InvalidDataException("远征存档引用了不存在的棋种或星级");
            }
            return PieceCatalog.Get(kind, star) ?? throw new InvalidDataException("远征存档引用的棋子图鉴配置已缺失");
        }

        /// <summary>用于恢复生命比例以外的数值，拦截不能安全进入模拟的特殊浮点值。</summary>
        private static bool CampaignNumberValid(float value)
        {
            return value >= 0f && !float.IsInfinity(value);
        }
    }
}
