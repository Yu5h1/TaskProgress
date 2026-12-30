import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { mkdir, mkdtemp, rm } from "node:fs/promises";
import { join, win32 } from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const project = readFileSync(
  new URL("../src/TaskProgress.Cli/TaskProgress.Cli.csproj", import.meta.url),
  "utf8",
);
const publish = readFileSync(new URL("../Publish.cmd", import.meta.url), "utf8");
const initialize = readFileSync(new URL("../Initialize.cmd", import.meta.url), "utf8");
const profile = readFileSync(
  new URL("../src/TaskProgress.Cli/Properties/PublishProfiles/WinX64.pubxml", import.meta.url),
  "utf8",
);

test("normal builds do not inherit publish-only runtime settings", () => {
  for (const property of [
    "RuntimeIdentifier",
    "SelfContained",
    "PublishSingleFile",
    "PublishTrimmed",
    "EnableCompressionInSingleFile",
    "IncludeNativeLibrariesForSelfExtract",
    "IncludeAllContentForSelfExtract",
  ]) {
    assert.doesNotMatch(project, new RegExp(`<${property}>`, "u"));
  }
});

test("initialization and publishing share the Windows single-file profile", () => {
  for (const [property, value] of Object.entries({
    RuntimeIdentifier: "win-x64",
    SelfContained: "true",
    PublishSingleFile: "true",
    PublishTrimmed: "false",
    EnableCompressionInSingleFile: "true",
    IncludeNativeLibrariesForSelfExtract: "true",
    IncludeAllContentForSelfExtract: "true",
  })) {
    assert.ok(profile.includes(`<${property}>${value}</${property}>`), `Missing ${property}=${value}`);
  }
  assert.match(initialize, /dotnet build .* -p:PublishProfile=WinX64/u);
  assert.match(publish, /dotnet publish .* -p:PublishProfile=WinX64 --no-restore/u);
  assert.match(initialize, /call npm\.cmd run ui:build/u);
  assert.doesNotMatch(publish, /\bnpm\b|RestoreConfigFile/u);
});

function checkMenu(file, expectedApplication) {
  const xml = readFileSync(file, "utf8");
  assert.doesNotMatch(xml, /show-scopes|Show Scopes/iu);
  for (const [command, label] of [["show", "show"], ["copy-url", "Copy URL"]]) {
    const item = xml.split(`<Item id="taskprogress-${command}">`)[1]?.split("</Item>")[0];
    assert.ok(item?.includes(`<MenuPath>task-progress\\${label}</MenuPath>`));
    assert.match(item, /<AllowFolder>true<\/AllowFolder>/u);
    assert.deepEqual([...item.matchAll(/<Argument>([^<]*)<\/Argument>/gu)].map(m => m[1]), [command]);
    const application = item.match(/<ApplicationPath>([^<]+)<\/ApplicationPath>/u)?.[1];
    assert.ok(application && !win32.isAbsolute(application));
    assert.equal(win32.normalize(application), expectedApplication);
  }
}

test("Show Scopes is a TP standalone tray command alongside the existing Copy URL", () => {
  const tray = JSON.parse(readFileSync(new URL("../taskprogress.trayapp", import.meta.url), "utf8"));
  assert.equal(tray.schema, 3);
  assert.deepEqual(tray.commands.filter(({ id }) => id === "show-scopes"),
    [{ id: "show-scopes", text: "Show Scopes" }]);
  assert.equal(tray.copy.URL, "http://127.0.0.1:8001/");
  assert.deepEqual(tray.process.arguments, ["worker"]);
});

test("the repository shell menu points to the Windows publish folder", () => {
  checkMenu(new URL("../taskprogress.shellmenu", import.meta.url), String.raw`Build\win-x64\task-progress.exe`);
});

test("the published shell menu stays beside its executable after moving", {
  skip: process.platform !== "win32",
}, async (t) => {
  const repo = fileURLToPath(new URL("../", import.meta.url));
  const validation = join(repo, "bin", "Validation", "ShellMenu", "Release");
  await mkdir(validation, { recursive: true });
  const output = await mkdtemp(join(validation, "搬移 & copy "));
  t.after(() => rm(output, { recursive: true, force: true }));
  execFileSync("dotnet", [
    "msbuild", "src/TaskProgress.Cli/TaskProgress.Cli.csproj", "-nologo",
    "-t:PublishShellMenuProfile", "-p:UseAppHost=true", `-p:PublishDir=${output}`,
  ], { cwd: repo });
  checkMenu(join(output, "taskprogress.shellmenu"), "task-progress.exe");
});
