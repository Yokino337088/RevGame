"""对低频白名单做真实 Roslyn 正反例，全部输入保存在内存中。"""

import json
from pathlib import Path
import subprocess
import unittest

import revpatch_guard


# 只授权这里的一次静态调用，同方法名、其它文件或嵌套回调都不继承许可。
RULE = dict(id="Story.Test", signature="bool(int)", method="Test", file="Flow/Intro.cs",
            owner="RevGame.Flow.Intro", caller="Open", parameters="int", reason="进入章节时判断一次")
SOURCE = ('namespace RevGame.Patches { public static class GameRules { [RevPatchable("Story.Test")] '
          'public static bool Test(int chapter) { return chapter > 0; } } }')
CALL = "namespace RevGame.Flow { class Intro { bool Open(int chapter) { return GameRulesPatch.Test(chapter); } } }"


class PatchGuardTests(unittest.TestCase):
    """验证手写入口不能冒用静态桥、回调、反射或手工注册资格。"""

    @classmethod
    def setUpClass(cls):
        """与正式门禁共用受 SDK 版本锚定的检查器，不依赖任何 Unity 工作区。"""
        cls.directory = Path(__file__).resolve().parent / "CSharp"
        subprocess.run(["dotnet", "build", "-c", "Release", "--nologo", "-v:q"],
                       cwd=cls.directory, check=True)

    def inspect(self, source=SOURCE, caller=CALL, extra=""):
        """向实际 C# 入口发送本次隔离的声明、调用和潜在的绕过脚本。"""
        files = {"Core/Patches/GameRules.cs": source, RULE["file"]: caller, "Combat/Fast.cs": extra}
        scope = {"Root": "Assets/GameScripts/", "Rules": [RULE], "Files": files}
        request = {"Files": [], "Bootstraps": [], "RuntimeDirectories": [], "PanelDirectories": [],
                   "InternalTypes": [], "Patches": scope}
        result = subprocess.check_output(["dotnet", "bin/Release/net8.0/RevPolicy.dll"], cwd=self.directory,
                                         input=json.dumps(request).encode())
        return [issue["Code"] for issue in json.loads(result)]

    def test_exact_pair_only(self):
        """同一份原生签名和受审调用点能通过，更换字段、参数或类型均阻断。"""
        self.assertEqual(self.inspect(), [])
        self.assertEqual(self.inspect(extra='class Other { object Read() => typeof(Widget).GetField("size"); }'), [])
        self.assertIn("REV250", self.inspect(caller=CALL.replace("return GameRulesPatch", "while (true) return GameRulesPatch")))
        for bad in (SOURCE.replace("Story.Test", "Combat.Step"), SOURCE.replace("bool Test", "int Test"),
                    SOURCE.replace("Test(int", "Fast(int"), SOURCE.replace("chapter > 0", "Test(chapter)")):
            self.assertIn("REV250", self.inspect(source=bad))
        for bad in ("", CALL.replace("Open(", "Update("), CALL.replace("Intro", "Fast"),
                    CALL.replace("Open(int", "Open(float"), CALL.replace("return ", "return () => ")):
            self.assertIn("REV250", self.inspect(caller=bad))

    def test_denied_extra_callers(self):
        """有效调用仍然存在时，再增加其它调用也必须拒绝，防止只检查是否找到合法样本。"""
        for bad in (CALL, "#if FUTURE_RELEASE\n" + CALL + "\n#endif",
                    "using T = RevGame.Patches.GameRulesPatch;", "using static RevGame.Patches.GameRules;",
                    "class Fast { object Eval() => GameRules.Test(1); }",
                    r"class Fast { object Eval() => Game\u0052ulesPatch.Test(1); }",
                    "class Fast { object Eval() => RevPatchCatalog.Slot1.Active; }",
                    'class Fast { object Eval() => RevPatch.Register("Any", "int(int)"); }',
                    'class Fast { object Eval() => Type.GetType("RevGame." + "Patches.GameRules"); }'):
            with self.subTest(source=bad):
                self.assertIn("REV250", self.inspect(extra=bad))

    def test_deny_ambiguous_policy(self):
        """名单为空、重复或以通配符扩大时不执行编译。"""
        for entries in ([], [RULE, RULE], [dict(RULE, file="**/Intro.cs")]):
            with self.assertRaises(ValueError):
                revpatch_guard.rules(json.dumps(dict(schema=1, rules=entries)))
