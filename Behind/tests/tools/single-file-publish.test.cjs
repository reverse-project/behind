const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

test("single-file publishing preserves referenced executable configuration outside the bundle", () => {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), "behind-single-file-test-"));
    try {
        const props = path.resolve(__dirname, "../../Directory.Build.props");
        fs.writeFileSync(path.join(directory, "Directory.Build.props"),
            `<Project><Import Project="${props}" /></Project>`);
        for (const project of ["Host", "Dependency"]) {
            fs.mkdirSync(path.join(directory, project));
        }
        fs.writeFileSync(path.join(directory, "Dependency", "Dependency.csproj"),
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>');
        fs.writeFileSync(path.join(directory, "Dependency", "Program.cs"),
            'public class Dependency { public static string Message() => "referenced"; public static void Main() {} }');
        fs.writeFileSync(path.join(directory, "Host", "Host.csproj"),
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><PublishSingleFile>true</PublishSingleFile><SelfContained>false</SelfContained></PropertyGroup><ItemGroup><ProjectReference Include="../Dependency/Dependency.csproj" /><Content Include="extra.deps.json" CopyToPublishDirectory="Always" /></ItemGroup></Project>');
        fs.writeFileSync(path.join(directory, "Host", "Program.cs"),
            'System.Console.WriteLine(Dependency.Message());');
        fs.writeFileSync(path.join(directory, "Host", "extra.deps.json"), "{}");
        const output = path.join(directory, "publish");
        const publish = spawnSync("dotnet", [
            "publish", path.join(directory, "Host", "Host.csproj"), "-c", "Release",
            "-o", output, "--ignore-failed-sources", "-p:NuGetAudit=false"
        ], { cwd: directory, encoding: "utf8" });
        assert.equal(publish.status, 0, publish.stdout + publish.stderr);
        assert.doesNotMatch(publish.stdout + publish.stderr, /NETSDK1236/);
        assert.ok(fs.existsSync(path.join(output, "Dependency.runtimeconfig.json")));
        assert.ok(fs.existsSync(path.join(output, "Dependency.deps.json")));
        assert.ok(fs.existsSync(path.join(output, "extra.deps.json")));
        assert.ok(!fs.existsSync(path.join(output, "Host.runtimeconfig.json")));
        const executable = path.join(output, process.platform === "win32" ? "Host.exe" : "Host");
        const run = spawnSync(executable, [], { cwd: output, encoding: "utf8" });
        assert.equal(run.status, 0, run.stderr);
        assert.equal(run.stdout.trim(), "referenced");
    } finally {
        fs.rmSync(directory, { recursive: true, force: true });
    }
});
