using System;
using RevGame.Core;
using RevGame.Pvp;
using RevGame.Pvp.Duel;
using RevGame.UI;
using RevGame.View;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>本部分集中实现游戏流程中的决斗回放相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class GameFlow
    {
        /// <summary>已校验、等待播放场景交割的录像。交割完或失败时立即释放该引用。</summary>
        private DuelReplayArchive _pendingDuelReplay;

        /// <summary>录像列表在正式大厅或决斗终局可以发起播放。</summary>
        internal bool OpenDuelReplay(string id)
        {
            if (_disposed || IsTransitioning || (Screen != GameScreen.Home &&
                (Screen != GameScreen.Pvp || RevServices.GetRequired<PvpService>().DuelSnapshot.Result == 0)))
            {
                LastError = "当前不能播放决斗回放";
                return false;
            }
            try
            {
                _pendingDuelReplay = DuelReplayStore.Load(id);
            }
            catch (Exception error)
            {
                LastError = "无法打开回放：" + error.Message;
                return false;
            }
            IsTransitioning = true;
            SwitchFromButtonAsync(GameScreen.DuelReplay);
            return true;
        }

        /// <summary>入场已进入独立域后借用实战两套图集，交付只读播放者与原决斗 HUD。</summary>
        private async RevTask PrepareDuelReplayAsync(PvpDuelView view)
        {
            var atlas = RevServices.GetRequired<GameSpriteAtlasService>();
            _duelHudAtlas = atlas.AcquireScopedAtlas("DuelHud");
            _duelDefeatAtlas = atlas.AcquireScopedAtlas("PvpDefeat");
            await _duelHudAtlas.WaitReadyAsync();
            await _duelDefeatAtlas.WaitReadyAsync();
            ThrowIfDisposed();
            var hud = await RevUI.OpenAsync<DuelHudPanel>();
            ThrowIfDisposed();
            if (hud == null || view == null || _pendingDuelReplay == null)
            {
                throw new InvalidOperationException("决斗回放场景未就绪");
            }
            var player = RevScope.Get(GameDomain.DuelReplay).Own(new DuelReplayPlayer(_pendingDuelReplay));
            view.AttachReplay(hud, player);
        }
    }
}
