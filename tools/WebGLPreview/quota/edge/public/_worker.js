// 仅转发给账号内绑定的预算服务，不接收代理目标或游戏资源。
export default {
    async fetch(request, env)
    {
        return env.BUDGET.fetch(request);
    }
};
