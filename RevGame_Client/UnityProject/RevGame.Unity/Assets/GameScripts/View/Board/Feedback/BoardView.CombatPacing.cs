// 棋盘节奏表现：只监听事实，区域格子用DOTween起伏，炸弹复用框架池化的技能特效零件。
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>本部分集中实现棋盘视图中的战斗节奏相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BoardView
    {
        /// <summary>本次棋盘表现的生效危险区格子数量，初始化时为空值。</summary>
        public int ActiveHazardCellCount
        {
            get
            {
                int count = 0;
                foreach (BoardCellView cell in _cells)
                {
                    if (cell != null && cell.HasHazardAnimation)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
        /// <summary>执行 Listen 战斗节奏，处理本次棋盘表现操作。</summary>
        private void ListenCombatPacing()
        {
            RevEvent.AddEventListener<RegionPulseInfo>(Events.RegionPulseWarning, OnRegionWarning, owner: this);
            RevEvent.AddEventListener<EnergyBombInfo>(Events.EnergyBombWarning, OnEnergyBombWarning, owner: this);
            RevEvent.AddEventListener<EnergyBombInfo>(Events.EnergyBombImpact, OnEnergyBombImpact, owner: this);
        }
        /// <summary>只访问预警矩形覆盖的格子，逐格延迟仍以未裁边的原始矩形计算。</summary>
        private void OnRegionWarning(RegionPulseInfo info)
        {
            if (_released)
            {
                return;
            }
            RectInt area = RegionWarningArea(info);
            for (int y = area.yMin; y < area.yMax; y++)
            {
                int row = y * Consts.BoardSize;
                int end = Mathf.Min(area.xMax, _cells.Count - row);
                // 格面按行依次加载。加载未完成时只读取已经挂到棋盘上的连续前缀。
                for (int x = area.xMin; x < end; x++)
                {
                    int localX = x - info.Origin.X;
                    int localY = y - info.Origin.Y;
                    // 外轮廓和播放时钟使用原边界。裁边后仍保留该格在原区域里的序号。
                    Vector4 edges = new Vector4(localX == 0 ? 1 : 0, localX == info.Size - 1 ? 1 : 0,
                        localY == 0 ? 1 : 0, localY == info.Size - 1 ? 1 : 0);
                    float delay = info.WarningSeconds + (localY * info.Size + localX) * info.CellDelaySeconds;
                    QueueHazardTile(_cells[row + x], delay, delay + .85f, edges);
                }
            }
        }

        /// <summary>求区域和棋盘的交集，返回左下含、右上不含的格坐标。无交集时无需遍历。</summary>
        internal static RectInt RegionWarningArea(RegionPulseInfo info)
        {
            if (info.Size <= 0)
            {
                return default;
            }
            int left = Mathf.Clamp(info.Origin.X, 0, Consts.BoardSize);
            int bottom = Mathf.Clamp(info.Origin.Y, 0, Consts.BoardSize);
            int right = (int)System.Math.Min((long)info.Origin.X + info.Size, Consts.BoardSize);
            int top = (int)System.Math.Min((long)info.Origin.Y + info.Size, Consts.BoardSize);
            return new RectInt(left, bottom, Mathf.Max(0, right - left), Mathf.Max(0, top - bottom));
        }
        /// <summary>收到能量炸弹预警后把操作转交 SpawnEnergyBomb，由它统一推进棋盘表现。</summary>
        private void OnEnergyBombWarning(EnergyBombInfo info)
        {
            SpawnEnergyBomb(info, true);
        }
        /// <summary>收到能量炸弹冲击后把操作转交 SpawnEnergyBomb，由它统一推进棋盘表现。</summary>
        private void OnEnergyBombImpact(EnergyBombInfo info)
        {
            SpawnEnergyBomb(info, false);
        }
        /// <summary>生成能量炸弹。</summary>
        private void SpawnEnergyBomb(EnergyBombInfo info, bool warning)
        {
            int generation = _effectGeneration;
            GamePoolRequests.GetAsync<BossSkillFxView>(fx =>
            {
                if (fx == null)
                {
                    RevLog.Warn("能量炸弹特效加载失败", "RevGame");
                    return;
                }
                if (_released || this == null || generation != _effectGeneration)
                {
                    RevPool.Return(fx, 0);
                    return;
                }
                _bossFx.Add(fx);
                fx.PlayEnergyBomb(info, warning, OnBossFxFinished);
            }, _viewRoot);
        }
        /// <summary>清理战斗节奏。</summary>
        private void ClearCombatPacing()
        {
            foreach (BoardCellView cell in _cells)
            {
                if (cell != null)
                {
                    cell.CancelHazardWave();
                }
            }
        }
    }
}
