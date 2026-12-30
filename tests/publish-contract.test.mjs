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

function showApplication(file) {
  const xml = readFileSync(file, "utf8");
  const item = xml.match(/<Item id="taskprogress-show">([\s\S]*?)<\/Item>/u)?.[1];
  assert.match(item, /<Argument>show<\/Argument>/u);
  const application = item.match(/<ApplicationPath>([^<]+)<\/ApplicationPath>/u)?.[1];
  assert.ok(application && !win32.isAbsolute(application));
  return application;
}

test("the repository shell menu points to the Windows publish folder", () => {
  const application = showApplication(new URL("../taskprogress.shellmenu", import.meta.url));
  assert.equal(win32.normalize(application), String.raw`Build\win-x64\task-progress.exe`);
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
  const application = showApplication(join(output, "taskprogress.shellmenu"));
  assert.equal(win32.normalize(application), "task-progress.exe");
});
