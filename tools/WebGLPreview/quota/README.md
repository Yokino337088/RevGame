# 网页试玩流量预算

正式站点仍用 GitHub Pages。单独运行 WebGL 正式包流水线就会生成并发布入口、rev-cache.js 和 rev-files.json，不需发布 AB 到 Releases。原生 Lite 下载源不变。

浏览器每次启动先查询 [预算状态](https://revgame-quota-yokino.pages.dev/status)。used 和 limit 都以字节为单位。按 UTC 自然月使用独立计数器，首次启用当月不包含启用前的流量。70 GB 是自设的月度估算预算。缓存未命中时，按正式站点清单中记录的文件大小预扣。下载中断不退回。入口文件、历史页面、绕过页面的直接访问和网络压缩会造成统计偏差。公开的调用来源检查不能证明已经实际下载，也不能防止有人重复申请。

本机回环预览不占用额度。线上浏览器需要 HTTPS、Service Worker 和可访问的预算接口。触及额度时提示下月恢复，服务或版本异常时提示刷新或下载客户端。存档继续使用 Unity 原有路径，缓存清理只处理 RevGame.Pages.Content.v1。

## 维护

正常更新游戏不需要部署 Cloudflare。修改服务时，在本目录用获得授权的 Wrangler 依次部署，避免提交登录凭据。

```powershell
wrangler deploy --config wrangler.jsonc
wrangler pages deploy public --cwd edge --project-name revgame-quota-yokino --branch main
```

Cloudflare Pages 只转发预算请求给绑定的 revgame-quota。核对状态接口允许正式站点跨域读取，确认 GitHub Pages 正式站点的清单可访问。更换入口前同步更新生成器。清空浏览器站点数据可能清掉游戏存档，排查缓存请只看对应的 Cache Storage。
