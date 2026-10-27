import { cp, mkdir, rm, stat, readFile, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';

const root = process.cwd();
const out = resolve(root, 'dist');
const formio = resolve(root, 'node_modules/@formio/js/dist');
const assets = ['formio.full.min.js', 'formio.full.min.css'];
for (const file of assets) {
  const info = await stat(resolve(formio, file));
  if (!info.isFile() || info.size === 0) throw new Error(`Missing build asset: ${file}`);
}
await rm(out, { recursive: true, force: true });
await mkdir(resolve(out, 'assets'), { recursive: true });
await mkdir(resolve(out, 'src'), { recursive: true });
const html = (await readFile(resolve(root, 'examples/index.html'), 'utf8'))
  .replaceAll('../node_modules/@formio/js/dist/', './assets/')
  .replaceAll('../src/', './src/');
await writeFile(resolve(out, 'index.html'), html);
for (const file of ['schema.js', 'interop.js']) {
  await cp(resolve(root, 'src', file), resolve(out, 'src', file));
}
for (const file of assets) await cp(resolve(formio, file), resolve(out, 'assets', file));
console.log('Static demo built in dist/');
