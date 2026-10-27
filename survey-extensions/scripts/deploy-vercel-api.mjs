import { createHash } from 'node:crypto';
import { readFile, readdir } from 'node:fs/promises';
import { resolve, relative, sep } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';

const token = process.env.VERCEL_TOKEN;
const teamId = process.env.VERCEL_ORG_ID;
const projectId = process.env.VERCEL_PROJECT_ID;
if (!token || !teamId || !projectId) throw new Error('Missing Vercel deployment credentials.');
const siteDir = resolve('dist');

async function collectFiles(directory) {
  const files = [];
  for (const entry of await readdir(directory, { withFileTypes: true })) {
    const fullPath = resolve(directory, entry.name);
    if (entry.isDirectory()) files.push(...await collectFiles(fullPath));
    else if (entry.isFile()) files.push(fullPath);
    else throw new Error(`Unexpected file type in build output: ${entry.name}`);
  }
  return files;
}

async function api(endpoint, { method = 'GET', headers = {}, body } = {}) {
  const response = await fetch(`https://api.vercel.com${endpoint}`, {
    method,
    headers: { Authorization: `Bearer ${token}`, ...headers },
    body,
  });
  if (!response.ok) {
    const detail = (await response.text()).slice(0, 1000);
    throw new Error(`Vercel API ${method} ${endpoint.split('?')[0]} failed (HTTP ${response.status}): ${detail}`);
  }
  return response;
}

const filePaths = await collectFiles(siteDir);
if (filePaths.length === 0 || !filePaths.some(path => relative(siteDir, path) === 'index.html')) {
  throw new Error('Expected a nonempty static demo with index.html in dist/.');
}
const files = [];
for (const fullPath of filePaths) {
  const data = await readFile(fullPath);
  const sha = createHash('sha1').update(data).digest('hex');
  const file = relative(siteDir, fullPath).split(sep).join('/');
  await api(`/v2/files?teamId=${encodeURIComponent(teamId)}`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/octet-stream',
      'x-vercel-digest': sha,
      'Content-Length': String(data.length),
    },
    body: data,
  });
  files.push({ file, sha, size: data.length });
  console.log(`Uploaded ${file} (${data.length} bytes)`);
}

const deploymentBody = {
  name: 'surveybuilder-demo',
  project: projectId,
  target: 'production',
  files,
  projectSettings: {
    framework: null,
    buildCommand: null,
    devCommand: null,
    installCommand: null,
    outputDirectory: null,
  },
  gitMetadata: {
    remoteUrl: 'https://github.com/ahmetsarikaya0696/SurveyBuilder',
    commitRef: 'main',
    commitSha: process.env.GITHUB_SHA,
    ci: true,
    ciType: 'github-actions',
  },
};
const created = await api(`/v13/deployments?teamId=${encodeURIComponent(teamId)}`, {
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(deploymentBody),
});
const deployment = await created.json();
if (!deployment.id) throw new Error('Vercel did not return a deployment ID.');
console.log(`Created deployment ${deployment.id}`);
for (let attempt = 0; attempt < 60; attempt++) {
  const result = await api(`/v13/deployments/${encodeURIComponent(deployment.id)}?teamId=${encodeURIComponent(teamId)}`);
  const current = await result.json();
  const state = current.readyState;
  if (state === 'READY') {
    console.log(`Production deployment READY: https://${current.url}`);
    process.exit(0);
  }
  if (['ERROR', 'CANCELED'].includes(state)) {
    throw new Error(`Deployment ${deployment.id} finished with status ${state}.`);
  }
  await sleep(4000);
}
throw new Error(`Deployment ${deployment.id} did not become READY within the CI verification window.`);
