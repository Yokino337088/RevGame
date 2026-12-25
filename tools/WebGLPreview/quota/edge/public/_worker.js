// 仅转发给账号内绑定的预算服务，不接收代理目标或游戏资源。
export default {
    async fetch(request, env)
    {
        // 307 必须交还给 Unity，不能让服务绑定继续请求下载地址。
        try
        {
            return await env.BUDGET.fetch(request, { redirect: "manual" });
        }
        catch
        {
            // 分包服务故障时停止自动重连，网页由原有异常页处理。
            const native = new URL(request.url).pathname.startsWith("/lite/");
            return new Response(null, { status: native ? 410 : 503, headers: { "Cache-Control": "no-store" } });
        }
    }
};
