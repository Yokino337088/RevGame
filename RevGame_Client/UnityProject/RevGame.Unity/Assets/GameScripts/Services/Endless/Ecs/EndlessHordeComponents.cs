using System;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>
    /// 无尽敌潮组件池。实体是固定槽号加代次，位置、生命与冷状态分开保存。
    /// 高频空间查询只读位置数组，不把灼烧、掉落等无关字段搬进查询工作集。
    /// 所有者是本局ECS World；仅存档时导出EndlessHorde快照，生产热循环不复制全场。
    /// </summary>
    public sealed class EndlessHordeComponents
    {
        /// <summary>位置组件，单位为棋格；槽位复用时必须由创建入口覆盖。</summary>
        public readonly Vector2[] Positions;
        /// <summary>活敌加入、跨桶或整体清空要求重建。死亡只需查询时剔除。</summary>
        internal int BucketVersion { get; private set; }
        /// <summary>生命组件。x为当前生命，y为上限，伤害只由无尽服务提交。</summary>
        private readonly Vector2[] _health;
        /// <summary>每个字覆盖 64 个槽号。置位表示敌人仍在场且生命已到零，等待按槽号结算。</summary>
        private readonly ulong[] _defeatedWords;
        /// <summary>待结算槽的数量。通常一整步没有死亡，此时直接跳过扫描。</summary>
        private int _defeatedCount;
        /// <summary>ulong 能保存的槽位标记数，与世界总容量无关。</summary>
        private const int SlotsPerDeathWord = 64;
        /// <summary>冷组件保存身份、状态时钟和奖励标签，位置/生命字段以独立组件为准。</summary>
        private readonly EndlessHorde[] _state;
        /// <summary>实体槽代次；同一槽死后再出生时递增，旧引用不能命中新实体。</summary>
        private readonly int[] _generation;
        /// <summary>同一个敌人的显示跳位序号。演出跳位时递增，普通移动不改变它。</summary>
        private readonly int[] _positionCuts;
        /// <summary>本步活跃实体槽号，按槽号稳定排序；查询顺序保持旧算法的并列选择约定。</summary>
        private readonly int[] _active;
        /// <summary>当前活跃槽快照长度，仅结构变化后更新；访问前由RefreshActive保证有效。</summary>
        private int _activeCount;
        /// <summary>出生/死亡标记变化时置位，移动/HP变化不导致无效名单重建。</summary>
        private bool _activeDirty = true;
        /// <summary>下一次寻找空槽的起点。其前的槽均已占用，低位腾空或清池时回退。</summary>
        private int _firstFreeSlot;
        /// <summary>按出生编号排序的槽号，只由当前世界使用，排队算法借用时不改变内容。</summary>
        private readonly int[] _birthSlots;
        /// <summary>排序时使用的出生编号，按世界容量预留，重建时覆盖实际范围。</summary>
        private readonly int[] _birthIds;
        /// <summary>出生、退场或活跃槽换了身份时置位，移动和扣血保留原出生顺序。</summary>
        private bool _birthOrderDirty = true;
        /// <summary>预排时仅为确实需要重建的名单单独留出一个工作块。</summary>
        internal bool BirthOrderDirty => _birthOrderDirty;
        /// <summary>所有会改变空间候选的写入版本；直接测试造局也通过同一提交点失效索引。</summary>
        public int SpatialVersion
        {
            get;
            private set;
        }
        /// <summary>组件写回的版本。显示层只在版本或逻辑时间变化后复制新样本。</summary>
        public uint PresentationVersion
        {
            get;
            private set;
        }

        /// <summary>提供无尽对局中长度的当前值。</summary>
        public int Length
        {
            get
            {
                return _state.Length;
            }
        }
        /// <summary>提供无尽对局中生效数量的当前值。</summary>
        public int ActiveCount
        {
            get
            {
                RefreshActive();
                return _activeCount;
            }
        }
        /// <summary>容量来自Excel并发预算；一次预分配，整局不增长、不保留历史实体。</summary>
        public EndlessHordeComponents(int capacity)
        {
            Positions = new Vector2[capacity];
            _health = new Vector2[capacity];
            _defeatedWords = new ulong[(capacity + SlotsPerDeathWord - 1) / SlotsPerDeathWord];
            _state = new EndlessHorde[capacity];
            _generation = new int[capacity];
            _positionCuts = new int[capacity];
            _active = new int[capacity];
            _birthSlots = new int[capacity];
            _birthIds = new int[capacity];
        }
        /// <summary>按槽读回值快照。写回更新组件和版本，腾空时让下一次出生重新检查低位。</summary>
        public EndlessHorde this[int slot]
        {
            get
            {
                EndlessHorde value = _state[slot];
                value.x = Positions[slot].x;
                value.y = Positions[slot].y;
                value.hp = _health[slot].x;
                value.maxHp = _health[slot].y;
                return value;
            }
            set
            {
                bool activationChanged = _state[slot].active != value.active;
                // 旧链可以暂留死亡槽，所有内外场查询都经 AddCandidate 复核存活。
                // 复活、复用空槽或活敌跨桶必须重建，否则新位置可能查不到。精确坐标仍每次写回。
                if (value.active && value.hp > 0 && (activationChanged || !(_health[slot].x > 0) ||
                    (Positions[slot].x != value.x && Mathf.FloorToInt(Positions[slot].x) != Mathf.FloorToInt(value.x)) ||
                    (Positions[slot].y != value.y && Mathf.FloorToInt(Positions[slot].y) != Mathf.FloorToInt(value.y))))
                {
                    BucketVersion++;
                }
                if (activationChanged || Positions[slot].x != value.x || Positions[slot].y != value.y)
                {
                    SpatialVersion++;
                }
                if (activationChanged)
                {
                    _activeDirty = true;
                    _birthOrderDirty = true;
                    if (!value.active && slot < _firstFreeSlot)
                    {
                        _firstFreeSlot = slot;
                    }
                }
                if (value.active && _state[slot].id != value.id)
                {
                    _generation[slot]++;
                    _birthOrderDirty = true;
                }
                // 只有生命或活动变化会影响死亡索引；普通移动仍只提交位置和表现版本。
                if (activationChanged || _health[slot].x != value.hp)
                {
                    UpdateDefeatedSlot(slot, value.active && value.hp <= 0);
                }
                Positions[slot] = new Vector2(value.x, value.y);
                _health[slot] = new Vector2(value.hp, value.maxHp);
                _state[slot] = value;
                PresentationVersion++;
            }
        }

        /// <summary>写回敌人前对照上次标记，负责伤害、恢复、移除和槽位复用的同一份索引。</summary>
        private void UpdateDefeatedSlot(int slot, bool defeated)
        {
            bool wasDefeated = _state[slot].active && _health[slot].x <= 0;
            if (wasDefeated == defeated)
            {
                return;
            }
            int word = slot / SlotsPerDeathWord;
            ulong bit = 1UL << (slot % SlotsPerDeathWord);
            if (defeated)
            {
                _defeatedWords[word] |= bit;
                _defeatedCount++;
            }
            else
            {
                _defeatedWords[word] &= ~bit;
                _defeatedCount--;
            }
        }

        /// <summary>从给定非负槽号起，返回当前第一个待结算槽。查询始终读最新写回，没有结果返回 -1。</summary>
        internal int FindNextDefeated(int firstSlot)
        {
            if (_defeatedCount == 0 || firstSlot >= Length)
            {
                return -1;
            }
            int word = firstSlot / SlotsPerDeathWord;
            int offset = firstSlot % SlotsPerDeathWord;
            ulong remaining = _defeatedWords[word] >> offset;
            // 略过整组空槽。首组已通过右移排除调用者刚刚走过的低位槽。
            while (remaining == 0)
            {
                if (++word == _defeatedWords.Length)
                {
                    return -1;
                }
                offset = 0;
                remaining = _defeatedWords[word];
            }
            while ((remaining & 1UL) == 0)
            {
                remaining >>= 1;
                offset++;
            }
            return word * SlotsPerDeathWord + offset;
        }
        /// <summary>判断存活条件是否成立，供无尽对局决定后续分支。</summary>
        public bool IsAlive(int slot)
        {
            return _state[slot].active && _health[slot].x > 0;
        }
        /// <summary>读取ActiveCount后按cursor取槽号；会修改结构的外层循环需复制槽号到自己的快照。</summary>
        public int ActiveSlot(int cursor)
        {
            return _active[cursor];
        }
        /// <summary>一次复制当前有效前缀，行军期间死亡和刷新不改变本步读取顺序。</summary>
        internal void CopyActiveTo(int[] destination)
        {
            RefreshActive();
            Array.Copy(_active, destination, _activeCount);
        }

        /// <summary>排队前取本世界按出生编号排序的活跃槽数量。只有成员或身份变化才重排。</summary>
        internal int RefreshBirthOrder()
        {
            if (_birthOrderDirty)
            {
                RefreshActive();
                // 连续出生时槽序常与出生序相同。只在严格递增时省掉排序，重复编号也走原比较路径。
                bool ascending = true;
                for (int i = 0; i < _activeCount; i++)
                {
                    int slot = _active[i];
                    _birthSlots[i] = slot;
                    _birthIds[i] = _state[slot].id;
                    if (i > 0 && _birthIds[i - 1] >= _birthIds[i])
                    {
                        ascending = false;
                    }
                }
                if (!ascending)
                {
                    Array.Sort(_birthIds, _birthSlots, 0, _activeCount);
                }
                _birthOrderDirty = false;
            }
            return _activeCount;
        }
        /// <summary>在刷新出生顺序后读取该名次对应的槽号。本轮借用期间不能修改世界结构。</summary>
        internal int BirthSlot(int order)
        {
            return _birthSlots[order];
        }
        /// <summary>返回最低可用槽号，满池返回 -1。查询本身不占用槽，出生成功后由写入口提交。</summary>
        public int FirstFree()
        {
            // 连续出生可跳过已检查过的占用前缀。死亡与清池会让起点回到可复用范围。
            while (_firstFreeSlot < Length && _state[_firstFreeSlot].active)
            {
                _firstFreeSlot++;
            }
            return _firstFreeSlot < Length ? _firstFreeSlot : -1;
        }
        /// <summary>开发态或延迟消费者核对槽代次，避免旧槽引用误认新实体。</summary>
        public int Generation(int slot)
        {
            return _generation[slot];
        }
        /// <summary>供表现程序集只读查询最近一次跳位的序号，用来判定能否跨两张样本插值。</summary>
        public int PositionCut(int slot)
        {
            return _positionCuts[slot];
        }
        /// <summary>规则方写回真实坐标后标记跳位。测试可在独立组件上调用。槽位身份及空间版本仍由原有写回维护。</summary>
        public void MarkPositionCut(int slot)
        {
            _positionCuts[slot]++;
            PresentationVersion++;
        }
        /// <summary>只在结构变化后扫描一次；纯移动和掉血不会反复重建活跃名单。</summary>
        private void RefreshActive()
        {
            if (!_activeDirty)
            {
                return;
            }
            _activeCount = 0;
            for (int slot = 0; slot < Length; slot++)
            {
                if (_state[slot].active)
                {
                    _active[_activeCount++] = slot;
                }
            }
            _activeDirty = false;
        }
        /// <summary>退出或读档前清组件、推进旧槽代次，并重置活跃名单与空槽起点。</summary>
        public void Clear()
        {
            Array.Clear(_state, 0, Length);
            Array.Clear(Positions, 0, Length);
            Array.Clear(_health, 0, Length);
            Array.Clear(_defeatedWords, 0, _defeatedWords.Length);
            _defeatedCount = 0;
            Array.Clear(_positionCuts, 0, Length);
            for (int i = 0; i < Length; i++)
            {
                _generation[i]++;
            }
            _activeCount = 0;
            _firstFreeSlot = 0;
            _activeDirty = true;
            _birthOrderDirty = true;
            SpatialVersion++;
            BucketVersion++;
            PresentationVersion++;
        }
        /// <summary>按原槽号导出独立快照，省略最后一个活跃槽之后的空槽。无敌人时返回空数组。</summary>
        public EndlessHorde[] Export()
        {
            RefreshActive();
            if (_activeCount == 0)
            {
                return Array.Empty<EndlessHorde>();
            }

            // 存档数组的下标就是槽号。中间的空槽保留默认值，恢复后并列目标和后续出生仍使用原来的槽。
            var result = new EndlessHorde[_active[_activeCount - 1] + 1];
            for (int cursor = 0; cursor < _activeCount; cursor++)
            {
                int slot = _active[cursor];
                result[slot] = this[slot];
            }
            return result;
        }
        /// <summary>已完整预检的存档在新World提交，不与旧局组件共享数组；兼容旧并发容量。</summary>
        public void Import(EndlessHorde[] snapshot)
        {
            Clear();
            for (int i = 0; i < snapshot.Length && i < Length; i++)
            {
                this[i] = snapshot[i];
            }
        }
    }
}
