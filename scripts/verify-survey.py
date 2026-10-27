"""Reproducible tests, packages and clean consumers; fails on the first failed check."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

parser = argparse.ArgumentParser()
parser.add_argument('--dotnet', default='dotnet')
args = parser.parse_args()
root = Path(__file__).resolve().parents[1]

def run(*command, cwd=root):
    subprocess.run(command, cwd=cwd, check=True)

def build(project):
    run(args.dotnet, 'build', str(root / 'dotnet' / project), '-p:UseSharedCompilation=false', '-m:1', '-v', 'quiet')

run('npm', 'test', '--prefix', 'survey-extensions')
for project in ['Survey.Core.Tests', 'Survey.Persistence.Tests', 'Survey.Api.Tests', 'Survey.Ui.Tests', 'Survey.Blazor.Tests']:
    build(project)
    run(args.dotnet, str(root / 'dotnet' / project / 'bin/Debug/net8.0' / (project + '.dll')))
build('samples/Survey.SampleHost')
run('python3', 'scripts/smoke-central-sample.py', '--dotnet', args.dotnet)
feed = root / 'artifacts/packages'
feed.mkdir(parents=True, exist_ok=True)
for package in ['SurveyBuilder.Client', 'SurveyBuilder.Mvc', 'SurveyBuilder.Blazor']:
    run(args.dotnet, 'pack', str(root / 'dotnet' / package), '-o', str(feed), '-p:UseSharedCompilation=false', '-m:1', '-v', 'quiet')
with tempfile.TemporaryDirectory(prefix='survey-consumers-') as temp:
    for name in ['PackageConsumer', 'UiPackageConsumer', 'WasmPackageConsumer']:
        target = Path(temp) / name
        shutil.copytree(root / 'dotnet/samples' / name, target, ignore=shutil.ignore_patterns('bin', 'obj'))
        run(args.dotnet, 'restore', str(target), '--source', str(feed), '--source', 'https://api.nuget.org/v3/index.json')
        run(args.dotnet, 'build', str(target), '--no-restore', '-p:UseSharedCompilation=false', '-m:1', '-v', 'quiet')
        if name == 'WasmPackageConsumer':
            run(args.dotnet, 'publish', str(target), '--no-restore', '-p:WasmBuildNative=false', '-p:UseSharedCompilation=false', '-m:1', '-o', str(root / 'artifacts/wasm'), '-v', 'quiet')
print('PASS: tests, HTTP sample, pack and clean package consumers')
