using System.Collections;
using System.Collections.Generic;
using RevGame.Core;

namespace RevGame.Endless
{
    /// <summary>
    /// 棋盘演员组件与实体编号索引。保留稳定遍历顺序供围棋规则适配，按Id查询为常数时间。
    /// 占格数据仍由BoardModel管理；此集合仅管理演员寿命，不自行修改棋盘。
    /// </summary>
    public sealed class EndlessActorComponents : IEnumerable<EndlessUnit>
    {
        /// <summary>保持固定动作顺序的演员组件列，最大为棋盘演员加盘外领主；不保留死演员。</summary>
        private readonly List<EndlessUnit> _ordered = new List<EndlessUnit>(81);
        /// <summary>从主名单按原顺序摘出的敌方引用，含盘外领主。阵营在登记期间固定，生命和位置从原演员实时读取。</summary>
        private readonly List<EndlessUnit> _enemies = new List<EndlessUnit>(81);
        /// <summary>登记中的敌人数，包括本步待移除的死敌，命中前仍要判断存活。</summary>
        internal int EnemyCount => _enemies.Count;
        /// <summary>按敌方相对次序取演员，避免每圈剑气、每条突刺都扫描全部友军。</summary>
        internal EndlessUnit EnemyAt(int index)
        {
            return _enemies[index];
        }
        /// <summary>本局实体编号到组件的索引，Add/Remove对称维护。</summary>
        private readonly Dictionary<int, EndlessUnit> _byId = new Dictionary<int, EndlessUnit>(81);
        /// <summary>登记、退出或清空演员时递增；原位升星和移动由棋盘占格版本记录。</summary>
        public uint RosterVersion { get; private set; }

        /// <summary>无尽对局读取的数量，由当前实例提供。</summary>
        public int Count => _ordered.Count;
        /// <summary>无尽对局读取的 this，由当前实例提供。</summary>
        public EndlessUnit this[int index] => _ordered[index];
        /// <summary>创建时登记唯一演员编号；替换已登记的演员组件前先解除原编号。</summary>
        public void Add(EndlessUnit actor)
        {
            _byId.Add(actor.Piece.Id, actor);
            _ordered.Add(actor);
            if (actor.Piece.Side == GameSide.Enemy)
            {
                _enemies.Add(actor);
            }
            RosterVersion++;
        }

        /// <summary>从演员名单及索引解除登记，成功时发布成员变化。</summary>
        public bool Remove(EndlessUnit actor)
        {
            int index = _ordered.IndexOf(actor);
            if (index < 0)
            {
                return false;
            }
            RemoveAt(index);
            return true;
        }
        /// <summary>同时移除身份索引、主名单和敌方名单中的同一演员，保持其余目标的命中顺序。</summary>
        public void RemoveAt(int index)
        {
            EndlessUnit actor = _ordered[index];
            if (actor.Piece.Side == GameSide.Enemy)
            {
                _enemies.Remove(actor);
            }
            _byId.Remove(actor.Piece.Id);
            _ordered.RemoveAt(index);
            RosterVersion++;
        }
        /// <summary>查找当前无尽对局，并通过输出参数带回本次判断所需的结果。</summary>
        public EndlessUnit Find(int id)
        {
            return _byId.TryGetValue(id, out EndlessUnit actor) ? actor : null;
        }
        /// <summary>离局或恢复前清除旧演员并作废表现层使用的旧名单。</summary>
        public void Clear()
        {
            _ordered.Clear();
            _byId.Clear();
            _enemies.Clear();
            RosterVersion++;
        }
        /// <summary>提供当前集合的顺序遍历入口。</summary>
        public List<EndlessUnit>.Enumerator GetEnumerator()
        {
            return _ordered.GetEnumerator();
        }
        /// <summary>提供当前集合的顺序遍历入口。</summary>
        IEnumerator<EndlessUnit> IEnumerable<EndlessUnit>.GetEnumerator()
        {
            return _ordered.GetEnumerator();
        }
        /// <summary>提供当前集合的顺序遍历入口。</summary>
        IEnumerator IEnumerable.GetEnumerator()
        {
            return _ordered.GetEnumerator();
        }
    }
}
