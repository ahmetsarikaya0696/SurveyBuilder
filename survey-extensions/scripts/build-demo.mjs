import { cp, mkdir, rm, stat, readFile, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';

const root = process.cwd();
const out = resolve(root, 'dist');
const vendorFiles = [
  ['bootstrap/dist/css/bootstrap.min.css', 'assets/bootstrap.min.css'],
  ['bootstrap-icons/font/bootstrap-icons.min.css', 'assets/bootstrap-icons/bootstrap-icons.min.css'],
  ['@formio/js/dist/formio.full.min.css', 'assets/formio.full.min.css'],
  ['@formio/js/dist/formio.full.min.js', 'assets/formio.full.min.js'],
];
for (const [file] of vendorFiles) {
  const info = await stat(resolve(root, 'node_modules', file));
  if (!info.isFile() || info.size === 0) throw new Error(`Missing build asset: ${file}`);
}
await rm(out, { recursive: true, force: true });
await mkdir(resolve(out, 'assets', 'bootstrap-icons'), { recursive: true });
await mkdir(resolve(out, 'src'), { recursive: true });
const html = (await readFile(resolve(root, 'examples/index.html'), 'utf8'))
  .replaceAll('../node_modules/bootstrap/dist/css/bootstrap.min.css', './assets/bootstrap.min.css')
  .replaceAll('../node_modules/bootstrap-icons/font/bootstrap-icons.min.css', './assets/bootstrap-icons/bootstrap-icons.min.css')
  .replaceAll('../node_modules/@formio/js/dist/', './assets/')
  .replaceAll('../src/', './src/')
  .replace('href="./demo.css"', 'href="./assets/demo.css"');
await writeFile(resolve(out, 'index.html'), html);
await cp(resolve(root, 'examples/demo.css'), resolve(out, 'assets/demo.css'));
await cp(
  resolve(root, 'node_modules/bootstrap-icons/font/fonts'),
  resolve(out, 'assets/bootstrap-icons/fonts'),
  { recursive: true },
);
for (const file of ['schema.js', 'interop.js']) {
  await cp(resolve(root, 'src', file), resolve(out, 'src', file));
}
for (const [source, target] of vendorFiles) {
  await mkdir(resolve(out, target, '..'), { recursive: true });
  await cp(resolve(root, 'node_modules', source), resolve(out, target));
}
const outputHtml = await readFile(resolve(out, 'index.html'), 'utf8');
for (const expected of [
  './assets/bootstrap.min.css',
  './assets/bootstrap-icons/bootstrap-icons.min.css',
  './assets/formio.full.min.css',
  './assets/demo.css',
  './assets/formio.full.min.js',
]) {
  if (!outputHtml.includes(expected)) throw new Error(`Missing asset reference: ${expected}`);
}
console.log('Standalone demo with Bootstrap, Bootstrap Icons, Form.io and app styles built in dist/');
