const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

const projects = [
    "src/Core/Behind.Core.Database.Migrator/Behind.Core.Database.Migrator.csproj",
    "src/Web/Behind.Web.Database.Migrator/Behind.Web.Database.Migrator.csproj",
    "src/Sites/Behind.Sites.FSE.Database.Migrator/Behind.Sites.FSE.Database.Migrator.csproj",
    "src/Web/Behind.Web/Behind.Web.csproj",
    "src/Sites/Behind.Sites.FSE/Behind.Sites.FSE.csproj"
];
const configurations = [
    "appsettings.json", "appsettings.Development.json", "backend.json", "caching.json",
    "database.json", "databasemigrator.json", "email.json", "fansub.json", "forum.json",
    "frontend.json", "markdownviewer.json", "security.json", "custom-module.json"
];

test("runtime configuration is copied only to Debug build output", () => {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), "behind-optional-config-test-"));
    try {
        const targets = path.resolve(__dirname, "../../src/Directory.Build.targets");
        fs.writeFileSync(path.join(directory, "Directory.Build.targets"),
            `<Project><Import Project="${targets}" Condition="Exists('${targets}')" /><ItemGroup><ProjectReference Remove="@(ProjectReference)" /><PackageReference Remove="@(PackageReference)" /></ItemGroup></Project>`);
        for (const project of projects) {
            for (const present of [[], configurations]) {
                for (const configuration of ["Debug", "Release"]) {
                    for (const singleFile of [false, true]) {
                        const fixture = fs.mkdtempSync(path.join(directory, "project-"));
                        const projectFile = path.join(fixture, path.basename(project));
                        fs.copyFileSync(path.resolve(__dirname, "../..", project), projectFile);
                        fs.writeFileSync(path.join(fixture, "Program.cs"), "System.Console.WriteLine(\"ok\");");
                        for (const file of present) {
                            fs.writeFileSync(path.join(fixture, file), "{}");
                        }
                        const isWeb = !project.includes("Migrator");
                        if (isWeb) {
                            fs.mkdirSync(path.join(fixture, "wwwroot"));
                            fs.writeFileSync(path.join(fixture, "wwwroot", "payload.json"), "{}");
                        }
                        const output = path.join(fixture, "publish");
                        const result = spawnSync("dotnet", [
                            "publish", projectFile, "-c", configuration, "-o", output,
                            "--ignore-failed-sources", "-p:SelfContained=false", "-p:NuGetAudit=false",
                            `-p:PublishSingleFile=${singleFile}`
                        ], { cwd: fixture, encoding: "utf8" });
                        assert.equal(result.status, 0, `${project}, ${configuration}, ${singleFile}: ${result.stdout}${result.stderr}`);
                        const builtFiles = fs.readdirSync(path.join(fixture, "bin", configuration), { recursive: true });
                        for (const file of configurations) {
                            assert.ok(!fs.existsSync(path.join(output, file)), `${project}: ${file} in publish output`);
                            assert.equal(builtFiles.some(item => path.basename(item) === file),
                                configuration === "Debug" && present.includes(file), `${project}: ${file} in build output`);
                        }
                        if (!singleFile) {
                            assert.ok(fs.existsSync(path.join(output, `${path.basename(project, ".csproj")}.runtimeconfig.json`)));
                        }
                        if (isWeb) {
                            assert.ok(fs.existsSync(path.join(output, "wwwroot", "payload.json")));
                        }
                    }
                }
            }
        }
    } finally {
        fs.rmSync(directory, { recursive: true, force: true });
    }
});

test("republishing removes previously published runtime configuration", () => {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), "behind-republish-config-test-"));
    try {
        const targets = path.resolve(__dirname, "../../src/Directory.Build.targets");
        fs.writeFileSync(path.join(directory, "Directory.Build.targets"),
            `<Project><Import Project="${targets}" Condition="'$(IncludeConfigurationInPublish)' != 'true'" /></Project>`);
        fs.writeFileSync(path.join(directory, "App.csproj"),
            '<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>');
        fs.writeFileSync(path.join(directory, "Program.cs"), "System.Console.WriteLine(\"ok\");");
        fs.writeFileSync(path.join(directory, "backend.json"), "{}");
        const output = path.join(directory, "publish");
        const args = [
            "publish", path.join(directory, "App.csproj"), "-c", "Release", "-o", output,
            "--ignore-failed-sources", "-p:SelfContained=false", "-p:NuGetAudit=false"
        ];
        const first = spawnSync("dotnet", [...args, "-p:IncludeConfigurationInPublish=true"],
            { cwd: directory, encoding: "utf8" });
        assert.equal(first.status, 0, first.stdout + first.stderr);
        assert.ok(fs.existsSync(path.join(output, "backend.json")));
        const second = spawnSync("dotnet", args, { cwd: directory, encoding: "utf8" });
        assert.equal(second.status, 0, second.stdout + second.stderr);
        assert.ok(!fs.existsSync(path.join(output, "backend.json")));
    } finally {
        fs.rmSync(directory, { recursive: true, force: true });
    }
});

test("publishing rejects preexisting configuration without deleting it", () => {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), "behind-stale-config-test-"));
    try {
        const targets = path.resolve(__dirname, "../../src/Directory.Build.targets");
        fs.writeFileSync(path.join(directory, "Directory.Build.targets"), `<Project><Import Project="${targets}" /></Project>`);
        fs.writeFileSync(path.join(directory, "App.csproj"),
            '<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>');
        fs.writeFileSync(path.join(directory, "Program.cs"), "System.Console.WriteLine(\"ok\");");
        const output = path.join(directory, "publish");
        fs.mkdirSync(output);
        fs.writeFileSync(path.join(output, "backend.json"), "{}");
        const result = spawnSync("dotnet", [
            "publish", path.join(directory, "App.csproj"), "-c", "Release", "-o", output,
            "--ignore-failed-sources", "-p:SelfContained=false", "-p:NuGetAudit=false"
        ], { cwd: directory, encoding: "utf8" });
        assert.notEqual(result.status, 0);
        assert.match(result.stdout + result.stderr, /publish directory contains unexpected JSON files/);
        assert.equal(fs.readFileSync(path.join(output, "backend.json"), "utf8"), "{}");
    } finally {
        fs.rmSync(directory, { recursive: true, force: true });
    }
});
