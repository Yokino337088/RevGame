#pragma once

#include "DuelTypes.h"

namespace RevGameCore
{
    // 输入是刚完成移动的黑白角色和本局规则。先计算双方命中，再统一扣血。
    // noDamage 为 true 时保留两席生命值，并照常返回各自打出的候选伤害。
    DuelHits ResolveDuelDamage(DuelFighters& fighters, const Settings& config, bool noDamage);
}
