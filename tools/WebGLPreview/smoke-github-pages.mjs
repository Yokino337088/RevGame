// 真实 Chromium 启动本轮 Pages 静态成品，并在进首屏后保存这一张画面供发布者核对。
import { chromium } from "playwright";
import { createReadStream } from "node:fs";
import { readFile, realpath, stat, writeFile } from "node:fs/promises";
import { createServer } from "node:http";
import { isAbsolute, relative, resolve, extname, sep } from "node:path";
import { pipeline } from "node:stream/promises";
import { setTimeout as pause } from "node:timers/promises";

// 试玩站发布在此子路径。浏览器每次使用自己的临时配置，存档与缓存都留在本轮。
const sitePrefix = "/RevGame/";
// 网页模板冷启动会预载的入口包。所有包都必须从本轮内容版号目录取到。
const bootBundles = ["WebGL", "atlas_uiloading", "atlas_boardstatus", "font_cjk", "material_background", "shared_shaders", "ui_loading"];
// 网页版从大厅启动。这两份资源由游戏主动加载，比下载完成或 Unity 标志出现更晚。
const lobbyBundles = ["ui_lobby", "lobby_cottage"];
// Pages 转换后已经去掉 Brotli 后缀。浏览器需要 Wasm 的准确 MIME 才能流式初始化。
const mimeTypes = { ".html": "text/html; charset=utf-8", ".js": "text/javascript", ".wasm": "application/wasm" };
// SwiftShader 无需显卡，冷启动仍需给托管机器留下解码、编译和绘制时间。
const bootTimeout = 150_000;

// 从转换结果取得准确的四个 Unity 文件和首屏 AB 路径，不依赖 Unity 的产物文件名前缀。
function bootFiles(html) {
  const assetsRoot = html.match(/const streamingAssetsUrl = "(StreamingAssets\/[a-f0-9]{16})";/)?.[1];
  const matches = [...html.matchAll(/\b(loader\.src|dataUrl|frameworkUrl|codeUrl)\s*[:=]\s*buildUrl\s*\+\s*"([\w.-]+)(?:\?v=[a-f0-9]+)?"/g)];
  if (!assetsRoot || new Set(matches.map(match => match[1])).size !== 4) {
    throw new Error("Pages 首页缺少内容版号目录或完整的 Unity 构建引用。");
  }
  return new Set([
    ...matches.map(match => `${sitePrefix}Build/${match[2]}`),
    ...[...bootBundles, ...lobbyBundles].map(name => `${sitePrefix}${assetsRoot}/WebGL/${name}`),
  ]);
}

// 用回环随机端口复现 GitHub Pages 的静态文件路由。浏览器关闭后会归还此服务。
async function serveSite(root) {
  const server = createServer(async (request, response) => {
    try {
      const path = decodeURIComponent(new URL(request.url, "http://localhost").pathname);
      if (!path.startsWith(sitePrefix) || (request.method !== "GET" && request.method !== "HEAD")) {
        response.writeHead(404).end();
        return;
      }
      const file = await realpath(resolve(root, path.slice(sitePrefix.length) || "index.html"));
      const child = relative(root, file);
      const info = await stat(file);
      if (isAbsolute(child) || child === ".." || child.startsWith(`..${sep}`) || !info.isFile()) {
        response.writeHead(404).end();
        return;
      }
      response.writeHead(200, {
        "Content-Type": mimeTypes[extname(file)] ?? "application/octet-stream",
        "Content-Length": info.size,
      });
      if (request.method === "HEAD") {
        response.end();
        return;
      }
      await pipeline(createReadStream(file), response);
    } catch {
      // 浏览器若提前断开，流自行清理。其余读取失败交给浏览器按 HTTP 错误记录。
      if (!response.headersSent) {
        response.writeHead(404).end();
      } else {
        response.destroy();
      }
    }
  });
  await new Promise((ready, fail) => server.once("error", fail).listen(0, "127.0.0.1", ready));
  return server;
}

// 从浏览器合成画面识别大厅右侧按钮。截图本身保留原尺寸，便于复核通过时的画面。
async function lobbyFrame(page) {
  // 页面中的画布铺满视口，整页截图能直接从合成器取像素，无需等待元素滚动或动画稳定。
  const frame = await page.screenshot({ timeout: 15_000 });
  const hasPicture = await page.evaluate(async (png) => {
    const image = await createImageBitmap(await (await fetch(`data:image/png;base64,${png}`)).blob());
    const sample = document.createElement("canvas");
    sample.width = 160;
    sample.height = 90;
    const context = sample.getContext("2d", { willReadFrequently: true });
    context.drawImage(image, 0, 0, sample.width, sample.height);
    image.close();

    // 五个按钮的纵向位置按 16:9 缩到 90 行。字体和动效可挡住一部分，仍应见到至少三个浅色的横排按钮底。
    // Unity 标志和营地加载遮挡均没有这组按钮。这两个画面哪怕已有资源请求，也不能算大厅已显示。
    const pixels = context.getImageData(0, 0, sample.width, sample.height).data;
    let visibleButtons = 0;
    for (const center of [35, 46, 56, 67, 78]) {
      let widest = 0;
      for (let y = center - 3; y <= center + 3; y++) {
        let warm = 0;
        for (let x = 109; x < 144; x++) {
          const offset = (y * sample.width + x) * 4;
          const red = pixels[offset];
          const green = pixels[offset + 1];
          const blue = pixels[offset + 2];
          if (red >= 218 && green >= 183 && blue >= 130 && red >= green && red - blue >= 12) {
            warm++;
          }
        }
        widest = Math.max(widest, warm);
      }
      if (widest >= 20) {
        visibleButtons++;
      }
    }
    return visibleButtons >= 3;
  }, frame.toString("base64"));
  return hasPicture ? frame : null;
}

// 大厅绘出后从普通窗口切到 4K 再缩回，核对真实缓冲是否及时升到原生像素并恢复预算。
async function checkDesktopResolution(page) {
  // 每项依次是 CSS 宽高和预期的 WebGL 缓冲宽高，设备像素比由测试上下文固定为 1。
  const cases = [[1920, 1080, 1920, 1080], [3840, 2160, 3840, 2160], [1920, 1080, 1920, 1080]];
  for (const [width, height, renderWidth, renderHeight] of cases) {
    await page.setViewportSize({ width, height });
    await page.waitForFunction(({ width, height, renderWidth, renderHeight }) => {
      const canvas = document.querySelector("#unity-canvas");
      const gl = canvas.getContext("webgl2") ?? canvas.getContext("webgl");
      return canvas.clientWidth === width && canvas.clientHeight === height
        && gl?.drawingBufferWidth === renderWidth && gl.drawingBufferHeight === renderHeight;
    }, { width, height, renderWidth, renderHeight }, { timeout: 15_000 });
  }
}

// 在相同发布地址开启一个隔离文档，验证正式 Wasm 的 CPU 归因和浏览器回调采样。
async function checkIsolatedPerformance(page, origin) {
  await page.addInitScript(() => { window.revGameAutomationStart = true; });
  const response = await page.goto(origin + sitePrefix, { waitUntil: "domcontentloaded", timeout: 30_000 });
  if (!response?.ok()) {
    throw new Error("隔离性能测试页面加载失败");
  }
  await page.waitForFunction(() => typeof document.querySelector("#unity-canvas")?.revAutomation?.request === "function", null, { timeout: bootTimeout });
  const result = await page.evaluate(async () => {
    const api = document.querySelector("#unity-canvas").revAutomation;
    // 每次调用都检查真实回执，异步等待有独立期限。
    async function call(action, args = {}) {
      const receipt = await api.request(action, args);
      if (!receipt.success) throw new Error(action + " " + receipt.message);
      return receipt.data;
    }
    async function until(action, args, done) {
      const limit = performance.now() + 30_000;
      while (performance.now() < limit) {
        const value = await call(action, args);
        if (done(value)) return value;
        await new Promise(resolve => setTimeout(resolve, 150));
      }
      throw new Error(action + " 未在期限内就绪");
    }
    await until("game.snapshot", {}, state => state.isolated);
    let runId;
    try {
      api.frames.start(1024, false, true);
      ({ runId } = await call("runtime.frame-budget.begin", { frames: 12, warmupFrames: 4 }));
      const sample = await until("runtime.frame-budget.state", { runId }, state => state.finished);
      const browserFrames = api.frames.stop();
      if (sample.status !== "completed" || sample.frames !== 12 || !sample.selected?.attributionValid ||
          !browserFrames.valid || !browserFrames.gpu || browserFrames.drawnFrames < 2) {
        throw new Error("正式隔离页没有返回完整帧归因和实际绘制。");
      }
      return { unityFrames: sample.frames, drawnFrames: browserFrames.drawnFrames, gpu: browserFrames.gpu };
    } finally {
      api.frames.cancel();
      if (runId) await call("runtime.frame-budget.cancel", { runId });
    }
  });
  console.log("正式 WebGL 隔离帧采样通过 " + JSON.stringify(result));
}

// 通过普通网页入口启动正式包，等关键请求和首屏画面一同就绪。异常或到期保留失败截图。
async function smoke(site, screenshot) {
  const root = await realpath(site);
  const missing = bootFiles(await readFile(resolve(root, "index.html"), "utf8"));
  const totalFiles = missing.size;
  const server = await serveSite(root);
  const origin = `http://127.0.0.1:${server.address().port}`;
  let browser;
  let page;
  try {
    browser = await chromium.launch({ args: ["--use-gl=angle", "--use-angle=swiftshader", "--enable-unsafe-swiftshader"] });
    page = await browser.newPage({ viewport: { width: 960, height: 540 }, deviceScaleFactor: 1 });
    // 托管 CI 的 CPU 核数会变化。固定报告的硬件信息，让 4K 路径每次都进入验收。
    await page.addInitScript(() => {
      Object.defineProperties(navigator, {
        hardwareConcurrency: { value: 8 },
        deviceMemory: { value: 8 },
      });
    });
    let error;
    page.on("pageerror", problem => { error ??= problem.message; });
    page.on("response", response => {
      const url = new URL(response.url());
      if (url.origin === origin && missing.has(url.pathname) && !response.ok()) {
        error ??= `${response.status()} ${url.pathname}`;
      }
    });
    page.on("requestfinished", request => {
      const url = new URL(request.url());
      if (url.origin === origin && request.method() === "GET") {
        missing.delete(url.pathname);
      }
    });
    page.on("requestfailed", request => {
      const url = new URL(request.url());
      const failure = request.failure()?.errorText;
      // Unity 可能取消被正式请求接替的预载，是否最终取到仍由 missing 跟踪。
      if (url.origin === origin && missing.has(url.pathname) && failure !== "net::ERR_ABORTED") {
        error ??= `${failure} ${url.pathname}`;
      }
    });

    const start = Date.now();
    const entry = await page.goto(origin + sitePrefix, { waitUntil: "domcontentloaded", timeout: 30_000 });
    if (!entry?.ok()) {
      throw new Error(`试玩首页请求失败，HTTP ${entry?.status() ?? "无回执"}`);
    }
    const canvas = page.locator("#unity-canvas");
    const status = page.locator("#status");
    const banner = page.locator("#warnings .error").first();
    while (Date.now() - start < bootTimeout) {
      if (error || await banner.isVisible()) {
        throw new Error(error || await banner.textContent());
      }
      if (missing.size === 0 && await status.count() === 1 && await status.isHidden() && await canvas.isVisible()) {
        const frame = await lobbyFrame(page);
        if (frame && !error && !await banner.isVisible()) {
          await checkDesktopResolution(page);
          if (error || await banner.isVisible()) {
            throw new Error(error || await banner.textContent());
          }
          await writeFile(screenshot, frame);
          if (await canvas.evaluate(element => "revAutomation" in element)) {
            throw new Error("普通试玩文档不应发布隔离测试接口");
          }
          console.log(`Chromium 大厅首屏已绘制，${totalFiles} 个启动请求完成，普通窗口、4K 和恢复预算验证通过，耗时 ${((Date.now() - start) / 1000).toFixed(1)} 秒。`);
          await page.close();
          page = await browser.newPage({ viewport: { width: 960, height: 540 }, deviceScaleFactor: 1 });
          await checkIsolatedPerformance(page, origin);
          return;
        }
      }
      await pause(500);
    }
    throw new Error(`等待可见首屏超时。未收到的启动文件：${[...missing].join(", ") || "无"}`);
  } catch (error) {
    await page?.screenshot({ path: screenshot, timeout: 5_000 }).catch(() => {});
    throw error;
  } finally {
    try {
      await browser?.close();
    } finally {
      await new Promise(done => server.close(() => done()));
    }
  }
}

// 入口只接受待发布目录和一张截图的路径，便于 CI 和本地用同一脚本取证。
const [site, screenshot] = process.argv.slice(2);
if (!site || !screenshot) {
  throw new Error("用法：node smoke-github-pages.mjs <Pages 成品目录> <截图路径>");
}
await smoke(site, screenshot);
