// ============================================================
// HandModel.cs —— 手牌的唯一数据来源。
// 为什么单独保存：两张同名牌仍是两张不同的牌，用编号才能准确消耗玩家点中的那张。
// 本类不认识按钮和图片；服务负责发牌、消费，界面只能读取 Cards。
// ============================================================
using System.Collections.Generic;
using RevGame.Core;

namespace RevGame.Battle
{
    /// <summary>一张不可变的手牌；Id 在本次游戏中不重复，避免旧按钮误打新牌。</summary>
    public sealed class HandCard
    {
        /// <summary>提供本模块中标识的当前值。</summary>
        public int Id
        {
            get;
        }
        /// <summary>提供本模块中种类的当前值。</summary>
        public PieceKind Kind
        {
            get;
        }
        /// <summary>提供本模块中星级的当前值。</summary>
        public StarTier Star
        {
            get;
        }
        /// <summary>用给定的标识、种类、星级建立手牌手牌的初始状态。</summary>
        public HandCard(int id, PieceKind kind, StarTier star)
        {
            Id = id;
            Kind = kind;
            Star = star;
        }
    }
    /// <summary>只处理手牌增删；阶段、额度和落点由 BattleService 统一校验。</summary>
    public sealed class HandModel
    {
        /// <summary>收集本模块当前使用的手牌条目。</summary>
        private readonly List<HandCard> _cards = new List<HandCard>();
        /// <summary>收集本模块当前使用的只读手牌条目。</summary>
        private readonly IReadOnlyList<HandCard> _readOnlyCards;
        /// <summary>保存下一个标识，供本模块读取。</summary>
        private int _nextId = 1;
        /// <summary>收集本模块当前使用的手牌条目。</summary>
        public IReadOnlyList<HandCard> Cards
        {
            get
            {
                return _readOnlyCards;
            }
        }
        /// <summary>创建手牌数据模型并设置供本模块使用的初始值。</summary>
        public HandModel()
        {
            // ★ 不直接把 List 当接口返回，否则外部仍可以强转回 List 并篡改手牌。
            _readOnlyCards = _cards.AsReadOnly();
        }
        /// <summary>查找当前本模块。</summary>
        public HandCard Find(int id)
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i].Id == id)
                {
                    return _cards[i];
                }
            }

            return null;
        }
        /// <summary>添加当前本模块。</summary>
        internal bool Add(PieceKind kind, StarTier star)
        {
            if (_cards.Count >= Consts.MaxHandSize)
            {
                return false;
            }
            _cards.Add(new HandCard(_nextId++, kind, star));
            return true;
        }
        /// <summary>移除当前本模块。</summary>
        internal bool Remove(int id)
        {
            HandCard card = Find(id);
            return card != null && _cards.Remove(card);
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>在同一个手牌槽替换为指定图鉴牌。产生新编号，使已缓存的旧操作不能误用新牌。</summary>
        internal HandCard ReplaceForDevelopment(int id, PieceKind kind, StarTier star)
        {
            for (int index = 0; index < _cards.Count; index++)
            {
                if (_cards[index].Id == id)
                {
                    var card = new HandCard(_nextId++, kind, star);
                    _cards[index] = card;
                    return card;
                }
            }
            return null;
        }
#endif
        /// <summary>清理当前本模块。</summary>
        internal void Clear()
        {
            _cards.Clear();
        }
    }
}
