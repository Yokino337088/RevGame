# 网页试玩流量预算

正式站点仍用 GitHub Pages。单独运行 WebGL 正式包流水线就会生成并发布入口、rev-cache.js 和 rev-files.json，不需发布 AB 到 Releases。原生 Lite 下载源不变。

浏览器每次启动先查询 [预算状态](https://revgame-quota-yokino.pages.dev/status)。used 和 limit 都以字节为单位。按 UTC 自然月使用独立计数器，首次启用当月不包含启用前的流量。70 GB 是自设的月度估算预算。缓存未命中时，按正式站点清单中记录的文件大小预扣。下载中断不退回。入口文件、历史页面、绕过页面的直接访问和网络压缩会造成统计偏差。公开的调用来源检查不能证明已经实际下载，也不能防止有人重复申请。

本机回环预览不占用额度。线上浏览器需要 HTTPS、Service Worker 和可访问的预算接口。触及额度时提示下月恢复，服务或版本异常时提示刷新或下载客户端。存档继续使用 Unity 原有路径，缓存清理只处理 RevGame.Pages.Content.v1。

## Windows 和 Android Lite

两端共享[独立的分包预算](https://revgame-quota-yokino.pages.dev/lite/status)，每个 UTC 自然月 70 GB。网页试玩使用另一个计数器。该预算是项目自设值，GitHub Raw 没有公开 100 GB 月限额。首次接入时，发布工具在 game-assets 写入 lite-gate.txt 并重新签发两端目录。新 Lite 包内置同样的受控路径。旧版已有直链不能强制改写，需要安装新版才能覆盖原有入口。

固定提交的清单按摘要核实后，服务只接受其中有分组的文件。每次请求预扣整个文件字节，307 跳回原件。续传、取消及重试可能比实际收到的数据计得更多。401 表示本次额度不足，410 表示目录或服务不可用，均停止该次自动重连。已安装文件、本地校验和 Full 不申请额度。原件和清单仍公开，直链流量无法计入，接口也不能证明下载完成。

编辑器在空闲大厅使用 `资源/分包限流提示` 查看提示，不消耗额度。真实预览沿用 `资源/连接分包 PC` 或 `资源/连接分包 Android`、`资源/下载分包 Chapter02`、`资源/下载详情` 和 `资源/退出分包`。真实请求计入分包预算。

## 维护

正常更新游戏不需要部署 Cloudflare。修改服务时，在本目录用获得授权的 Wrangler 依次部署，避免提交登录凭据。

```powershell
wrangler deploy --config wrangler.jsonc
wrangler pages deploy public --cwd edge --project-name revgame-quota-yokino --branch main
```

Cloudflare Pages 只转发预算请求给绑定的 revgame-quota。核对状态接口允许正式站点跨域读取，确认 GitHub Pages 正式站点的清单可访问。更换入口前同步更新生成器。清空浏览器站点数据可能清掉游戏存档，排查缓存请只看对应的 Cache Storage。
