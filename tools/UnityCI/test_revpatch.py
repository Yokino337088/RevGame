"""RevPatch 发布回归只操作临时文件、内存密钥和 file 协议的隔离 Git 远端。"""

import base64
from contextlib import chdir
import io
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import padding, rsa

import release
import release_checks
import resource_groups as groups
import revpatch


def test_key():
    """为当前进程生成独立的测试公私钥，避免使用机器或仓库的任何真实凭据。"""
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    modulus = base64.b64encode(key.public_key().public_numbers().n.to_bytes(256, "big")).decode("ascii")
    pem = key.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8,
                            serialization.NoEncryption()).decode("ascii")
    return modulus, pem


def decode_signed(envelope, modulus):
    """用接收端的固定公钥重新验证原始字节，不能只检查 JSON 形状。"""
    doc = json.loads(envelope)
    raw = base64.b64decode(doc["payload"], validate=True)
    signature = base64.b64decode(doc["signature"], validate=True)
    public = rsa.RSAPublicNumbers(65537, int.from_bytes(base64.b64decode(modulus), "big")).public_key()
    public.verify(signature, raw, padding.PKCS1v15(), hashes.SHA256())
    return json.loads(raw)


class PatchPublication(unittest.TestCase):
    """同一规则、不同宿主、两种资源和两种渠道交叉验证。"""

    @classmethod
    def setUpClass(cls):
        """只对本组临时测试复用密钥，保持三种签名职责分离。"""
        cls.asset, cls.asset_key = test_key()
        cls.logic, cls.logic_key = test_key()
        cls.lan, cls.lan_key = test_key()

    def setUp(self):
        """建立带两个假 AB 的小工程和空白远端，所有 Git 子进程限制为本机文件协议。"""
        folder = self.enterContext(tempfile.TemporaryDirectory())
        self.root = Path(folder).resolve()
        self.repo = self.root / "repo"
        self.repo.mkdir()
        self.enterContext(chdir(self.repo))
        self.enterContext(patch.dict(os.environ, {"GIT_ALLOW_PROTOCOL": "file", "GIT_TERMINAL_PROMPT": "0",
                                                "GIT_CONFIG_NOSYSTEM": "1", "GIT_CONFIG_GLOBAL": os.devnull,
                                                "GIT_CONFIG_COUNT": "0", "GITHUB_STEP_SUMMARY": ""}))
        for key in ("GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "REVGAME_ASSET_SIGNATURE_KEY",
                    "REVGAME_PATCH_SIGNATURE_KEY"):
            os.environ.pop(key, None)
        self.project = self.repo / revpatch.PROJECT
        self.enterContext(patch.multiple(release, REPO=self.repo, PROJECT=self.project))
        self.enterContext(patch.object(groups, "public_key", return_value=self.asset))
        self.enterContext(patch.object(groups, "catalog", side_effect=self.catalog))
        self.enterContext(patch.object(release, "bundle_inventory", return_value={}))
        self.git("init", "-b", "main")
        self.git("config", "user.name", "Fixture")
        self.git("config", "user.email", "fixture@example.invalid")
        self.git("init", "--bare", "-b", "main", str(self.root / "origin.git"))
        self.git("remote", "add", "origin", str(self.root / "origin.git"))
        tools = self.repo / "tools/UnityCI"
        tools.mkdir(parents=True)
        (tools / "patch_public_key.txt").write_text(self.logic, encoding="ascii")
        (tools / "patch_lan_public_key.txt").write_text(self.lan, encoding="ascii")
        # 临时工程也必须有与自身两个虚拟规则严格对应的名单，生产代码没有测试绕行开关。
        allowlist = self.repo / revpatch.ALLOWLIST
        allowlist.parent.mkdir()
        entries = [dict(id=name, signature="int(int)", method=name.split(".")[1], file="UI/Mock.cs",
                        owner="RevGame.Mock", caller="Render", parameters="", reason="隔离发布测试")
                   for name in ("Endless.Level", "UI.Ratio")]
        allowlist.write_bytes(groups.encode(dict(schema=1, rules=entries)))
        (self.project / "Assets/Resources").mkdir(parents=True)
        (self.repo / revpatch.RULES).mkdir(parents=True)
        (self.repo / revpatch.BRIDGE).write_text("GeneratedBridge()", encoding="utf-8")
        self.bundles = self.project / "Assets/StreamingAssets"
        for platform in groups.TARGETS:
            (self.bundles / platform).mkdir(parents=True)
            (self.bundles / platform / "card").write_bytes(b"UnityFS-data")
        self.out = self.root / "compiled"
        self.out.mkdir()
        self.make_build(b"v1")

    def git(self, *args):
        """每次只在临时仓库执行，不将调用方的认证、工作区和索引传给测试。"""
        return subprocess.check_output(["git", *args], cwd=self.repo)

    def catalog(self, folder):
        """使用真实 AB 字节摘要并固定依赖签名，隔离 Unity 构建自有的验证逻辑。"""
        contents = (folder / "card").read_bytes()
        row = dict(name="card", size=len(contents), groups=["Endless"], sha256=revpatch.sha(contents))
        return dict(schema=1, platform=folder.name, compatibility="e" * 64, files=[row])

    def make_build(self, body):
        """模拟同一次编译有两份方法，只有第一份随规则版本变化。"""
        (self.repo / revpatch.RULES / "Rules.cs").write_bytes(body)
        self.git("add", "-A")
        self.git("commit", "--allow-empty", "-m", "test patch")
        self.git("push", "origin", "main")
        files = []
        contract = ""
        for name, data in (("Endless.Level", body), ("UI.Ratio", b"unchanged")):
            digest = revpatch.sha(data)
            files.append(dict(id=name, signature="int(int)", size=len(data), sha256=digest))
            contract += name + "\nint(int)\n"
            (self.out / (digest + ".rvp")).write_bytes(data)
        index = dict(schema=1, contract=revpatch.sha(contract.encode()), host="d" * 64, files=files)
        (self.out / "index.json").write_bytes(groups.encode(index))
        (self.out / "bridge.cs").write_bytes((self.repo / revpatch.BRIDGE).read_bytes())
        (self.out / "source.json").write_bytes(groups.encode({"source": revpatch.source_id()}))
        return index

    def publish(self, enabled=True):
        """用原有发布入口执行真实 Git 快进，并读取发布后的精确分支提交。"""
        os.environ["REVGAME_ASSET_SIGNATURE_KEY"] = self.asset_key
        if enabled:
            os.environ["REVGAME_PATCH_SIGNATURE_KEY"] = self.logic_key
        groups.publish(self.out)
        return self.git("ls-remote", "origin", "refs/heads/game-assets").decode().split()[0]

    def snapshot(self, commit, platform="PC", channel="preview"):
        """读取双签名快照，逐项核实不可变地址确实存在且内容与摘要一致。"""
        path = f"{platform}/updates/{channel}/latest.json"
        doc = decode_signed(self.git("show", f"{commit}:{path}"), self.logic)
        self.assertEqual((doc["platform"], doc["channel"]), (platform, channel))
        assets = decode_signed(doc["resources"], self.asset)
        self.assertEqual(assets["version"], doc["resourceVersion"])
        self.assertEqual(json.loads(doc["resources"]), json.loads(self.git("show", f"{commit}:{platform}/latest.json")))
        revision = doc["root"].split("/")[-4]
        self.assertIn("/" + revision + "/", assets["root"])
        for item in doc["files"]:
            raw = self.git("show", f"{revision}:{platform}/patches/{item['sha256']}.rvp")
            self.assertEqual((len(raw), revpatch.sha(raw)), (item["size"], item["sha256"]))
        return doc

    def test_incremental_and_mixed_host(self):
        """检查不重复发版、单个方法变化、旧版保留以及混合提交的强制宿主隔离。"""
        original = self.publish()
        for platform in groups.TARGETS:
            for channel in revpatch.CHANNELS:
                self.snapshot(original, platform, channel)
        self.assertEqual(self.publish(), original)
        first = self.snapshot(original)
        self.make_build(b"v2")
        second = self.snapshot(self.publish())
        self.assertEqual(first["host"], second["host"])
        self.assertEqual(first["resourceVersion"], second["resourceVersion"])
        self.assertNotEqual(first["codeVersion"], second["codeVersion"])
        self.assertGreater(second["generation"], first["generation"])
        self.assertEqual(first["files"][1], second["files"][1])
        self.assertEqual(self.snapshot(original), first)
        (self.repo / revpatch.BRIDGE).parent.joinpath("Native.cs").write_text("Host()", encoding="utf-8")
        self.make_build(b"v3")
        third = self.snapshot(self.publish())
        self.assertNotEqual(second["host"], third["host"])
        self.assertIn("新客户端", third["notes"])

    def test_allowlist_is_bound_to_base_and_exact_index(self):
        """改调用边界即改变宿主；有未授权方法、错签名或缺方法时一律拒绝读回。"""
        listing = self.repo / revpatch.ALLOWLIST
        policy = json.loads(listing.read_bytes())
        before = revpatch.host_id("PC", "a" * 64, "b" * 64)
        policy["rules"][0]["caller"] = "Open"
        listing.write_bytes(groups.encode(policy))
        self.assertNotEqual(before, revpatch.host_id("PC", "a" * 64, "b" * 64))
        policy["rules"][0]["signature"] = "bool(int)"
        listing.write_bytes(groups.encode(policy))
        with self.assertRaisesRegex(ValueError, "REV250"):
            revpatch.read_build(self.out)
        policy["rules"] = policy["rules"][1:]
        listing.write_bytes(groups.encode(policy))
        with self.assertRaisesRegex(ValueError, "REV250"):
            revpatch.read_build(self.out)

    def test_resource_only_then_restore_signing(self):
        """代码私钥缺失时保留上次联合版本，补回私钥后同样的源树仍能正确补签。"""
        first = self.snapshot(self.publish())
        (self.bundles / "PC/card").write_bytes(b"updated texture")
        self.make_build(b"v1")
        kept = self.publish(enabled=False)
        old = decode_signed(self.git("show", f"{kept}:PC/updates/preview/latest.json"), self.logic)
        self.assertEqual(first, old)
        new = self.snapshot(self.publish())
        self.assertNotEqual(first["resourceVersion"], new["resourceVersion"])
        self.assertEqual(first["host"], new["host"])
        self.assertEqual(first["codeVersion"], new["codeVersion"])
        self.assertEqual(self.git("status", "--porcelain"), b"")

    def test_publish_rejects_racing_main_and_remains_atomic(self):
        """构建机固定旧提交后远端 main 前进，四份联合清单及旧资源入口须一起保持原状。"""
        original = self.publish()
        self.make_build(b"v2")
        newer = self.git("commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", "newer").decode().strip()
        self.git("push", "origin", f"{newer}:refs/heads/main")
        with self.assertRaisesRegex(RuntimeError, "main 已前进"):
            self.publish()
        actual = self.git("ls-remote", "origin", "refs/heads/game-assets").decode().split()[0]
        self.assertEqual(actual, original)

    def test_previous_signature_is_bound_to_role_and_platform(self):
        """拒绝错平台、错发布渠道或被修改的旧批次，不能让不可信数据改变递增规则。"""
        from cryptography.exceptions import InvalidSignature
        commit = self.publish()
        entry = json.loads(self.git("show", f"{commit}:PC/updates/preview/latest.json"))
        with self.assertRaisesRegex(ValueError, "渠道"):
            revpatch.published_generation(entry, "PC", "release")
        with self.assertRaisesRegex(ValueError, "平台"):
            revpatch.published_generation(entry, "Android", "preview")
        entry["payload"] = base64.b64encode(b'{"generation":8888888888888}').decode()
        with self.assertRaises(InvalidSignature):
            revpatch.published_generation(entry, "PC", "preview")

    def test_missing_validation_receipt_cannot_block_forever(self):
        """模拟 GitHub Actions 列表短时滞后，无对应任务时很快退出且不能签发。"""
        missing = release_checks.CheckResult("revgame-policy.yml", "未找到该提交的 main 常规检查", "local")

        def tick(read, **options):
            """推进模拟时钟，不执行网络请求也不真实等待。"""
            self.assertEqual(read()[0].status, "queued")
            self.assertLessEqual(options["timeout"], 3600)
            return read()

        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "local/fixture"}), \
                patch.object(revpatch.time, "monotonic", side_effect=(10, 11, 101)), \
                patch.object(release_checks, "read_checks", return_value=[missing]), \
                patch.object(release_checks, "wait_for_checks", side_effect=tick):
            with self.assertRaisesRegex(RuntimeError, "拒绝签发"):
                revpatch.gate(revpatch.source_id())

    def test_reject_bad_bridge_hash_contract_and_key(self):
        """不允许改签名、冒用资源密钥、复用旧调用桥或写出损坏补丁。"""
        build = revpatch.read_build(self.out)
        with self.assertRaises(ValueError):
            revpatch.signed_index({}, self.asset_key)
        index = json.loads((self.out / "index.json").read_bytes())
        index["files"][0]["signature"] = "float(int)"
        (self.out / "index.json").write_bytes(groups.encode(index))
        with self.assertRaisesRegex(ValueError, "签名"):
            revpatch.read_build(self.out)
        self.make_build(b"v1")
        (self.out / (build.files[0]["sha256"] + ".rvp")).write_bytes(b"v0")
        with self.assertRaisesRegex(ValueError, "内容"):
            revpatch.read_build(self.out)
        (self.out / "bridge.cs").write_text("Uncommitted bridge", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "入口"):
            revpatch.read_build(self.out)

    def test_player_baseline_roles_and_cleanup(self):
        """完整包不依赖 GitHub，精简包用已核对版本，正式包没有局域网公钥。"""
        with self.assertRaisesRegex(ValueError, "AOT"):
            revpatch.stage_player(self.out, self.root, "PC", False, False)
        contract = revpatch.read_build(self.out).contract
        data = f"// <auto-generated/>\n// RevPatch AOT v1，调用约定 {contract}\nclass NativeRule {{}}\n".encode()
        (self.out / "aot.cs").write_bytes(data)
        marker = dict(source=revpatch.source_id(), aotSha256=revpatch.sha(data))
        (self.out / "source.json").write_bytes(groups.encode(marker))
        # 已有脚本是别人的工作。失败恢复没有本次凭证时，不得移走脚本。
        collision = self.project / revpatch.AOT
        collision.write_bytes(b"existing")
        with self.assertRaisesRegex(ValueError, "占用"):
            revpatch.stage_player(self.out, self.root, "PC", False, False)
        revpatch.restore_player(self.root)
        self.assertEqual(collision.read_bytes(), b"existing")
        collision.unlink()
        for platform in groups.TARGETS:
            plan = self.catalog(self.bundles / platform)
            delivery = dict(version=revpatch.sha(groups.encode(plan)), root="https://example.invalid/bundles/")
            (self.bundles / platform / "BuildManifest.json").write_bytes(groups.encode(dict(delivery=delivery)))
            for lite in (True, False):
                for preview in (True, False):
                    receipt = revpatch.stage_player(self.out, self.root, platform, lite, preview)
                    path = self.project / revpatch.BASE
                    aot = self.project / revpatch.AOT
                    self.assertEqual(aot.read_bytes(), data)
                    doc = json.loads(path.read_bytes())
                    self.assertEqual(doc["lanModulus"], self.lan if preview else "")
                    self.assertEqual(doc["baseline"]["resourceVersion"], delivery["version"])
                    self.assertEqual(doc["delivery"]["root"], delivery["root"] if lite else "")
                    revpatch.verify_player(self.root, receipt)
                    revpatch.restore_player(self.root)
                    self.assertFalse(path.exists())
                    self.assertFalse(path.with_suffix(".json.meta").exists())
                    self.assertFalse(aot.exists())
                    self.assertFalse(aot.with_suffix(".cs.meta").exists())
        (self.out / "aot.cs").write_bytes(b"wrong revision")
        with self.assertRaisesRegex(ValueError, "AOT"):
            revpatch.stage_player(self.out, self.root, "PC", False, False)

    def test_preview_is_signed_without_a_key_file(self):
        """验证预览直接从管道读密钥，拒绝公网、凭据、路径、无端口和伪造来源。"""
        output = self.root / "lan"
        for bad in ("http://8.8.8.8:8000", "http://admin@127.0.0.1:8000", "http://192.168.1.2:8000/external",
                    "http://127.0.0.1", "http://10.0.0.1:0", "http://10.0.0.1:12345?x"):
            with self.assertRaises(ValueError):
                revpatch.preview_origin(bad)
        with patch.object(revpatch, "compile_rules", return_value=revpatch.read_build(self.out)), \
                patch.object(revpatch.sys, "stdin", io.TextIOWrapper(io.BytesIO(self.lan_key.encode()))):
            revpatch.preview("PC", "http://127.0.0.1:8012", output, Path("-"), "test")
        doc = decode_signed((output / "PC/updates/preview/latest.json").read_bytes(), self.lan)
        self.assertEqual((doc["resources"], doc["channel"]), ("", "preview"))
        self.assertEqual(len(list(output.rglob("*.rvp"))), 2)
        self.assertNotIn(self.lan_key.encode(), groups.encode(doc))


class PreviewEndpoint(unittest.TestCase):
    """只在 CI 的本地回环端口检查专用只读服务，不打开工程或连接游戏。"""

    def test_range_and_path_filter(self):
        """读同一签名对象的全部、末段、越界；拒绝目录、其他平台和任何非清单文件。"""
        from http.client import HTTPConnection
        import threading
        from revpatch_preview import Directory

        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "PC/patches" / ("a" * 64 + ".rvp")
            path.parent.mkdir(parents=True)
            path.write_bytes(b"0123456789")
            with Directory("127.0.0.1", 0, "PC", Path(temp)) as server:
                thread = threading.Thread(target=server.serve_forever, daemon=True)
                thread.start()
                try:
                    def request(relative, headers=None):
                        """每条请求都释放网络句柄，避免失败后锁住临时目录。"""
                        connection = HTTPConnection("127.0.0.1", server.server_port, timeout=5)
                        try:
                            connection.request("GET", relative, headers=headers or {})
                            response = connection.getresponse()
                            return response.status, response.read(), response.getheader("Content-Range")
                        finally:
                            connection.close()

                    route = "/PC/patches/" + path.name
                    self.assertEqual(request(route), (200, b"0123456789", None))
                    self.assertEqual(request(route, {"Range": "bytes=4-"}), (206, b"456789", "bytes 4-9/10"))
                    self.assertEqual(request(route, {"Range": "bytes=10-"})[0], 416)
                    for target in ("/", "/PC/../other.pem", route + "?view", "/Android/updates/preview/latest.json"):
                        self.assertEqual(request(target)[0], 404)
                finally:
                    server.shutdown()
                    thread.join()


if __name__ == "__main__":
    unittest.main()
