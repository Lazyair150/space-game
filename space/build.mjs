/* ==========================================================================
   build.mjs —— 把 src/ 的 ES Modules 打成单文件经典脚本 src/bundle.js
   目的：legacy.html 双击（file://）仍可运行经典入口；正式 index.html 使用 HTTP ES Module。
   零依赖，仅用 Node 内置模块。

   用法：node build.mjs [--check]
   --check 只校验 bundle 是否与源码一致，不写文件。
   ========================================================================== */

import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join, posix } from 'node:path';

const root = dirname(fileURLToPath(import.meta.url));
const ENTRY = 'src/main.js';
const OUT = 'src/bundle.js';

const IMPORT_RE = /import\s*\{([\s\S]*?)\}\s*from\s*['"]([^'"]+)['"]\s*;?/g;
const EXPORT_FN_RE = /\bexport\s+(async\s+)?function\s+([A-Za-z_$][\w$]*)/g;
const EXPORT_VAR_RE = /\bexport\s+(const|let|var)\s+([A-Za-z_$][\w$]*)/g;
const EXPORT_CLASS_RE = /\bexport\s+class\s+([A-Za-z_$][\w$]*)/g;
const EXPORT_LIST_RE = /\bexport\s*\{([^}]*)\}\s*;?/g;

function resolveId(importerId, spec) {
  if (!spec.startsWith('.')) {
    throw new Error(`[build] 只支持相对路径导入：${importerId} -> ${spec}`);
  }
  return posix.normalize(posix.join(posix.dirname(importerId), spec));
}

function load(id) {
  return readFileSync(join(root, id), 'utf8').replace(/\r\n?/g, '\n');
}

/** 深度优先收集模块，返回依赖在前的顺序（图无环） */
function collect(id, seen, order) {
  if (seen.has(id)) return;
  seen.add(id);
  const source = load(id);
  for (const m of source.matchAll(IMPORT_RE)) {
    collect(resolveId(id, m[2]), seen, order);
  }
  order.push(id);
}

function transform(id) {
  let body = load(id);
  const exported = new Set();

  if (/\bimport\s*\(/.test(body)) {
    throw new Error(`[build] 不支持动态 import()：${id}`);
  }

  body = body.replace(IMPORT_RE, (whole, names, spec) => {
    const target = resolveId(id, spec);
    return `const { ${names.trim()} } = __req(${JSON.stringify(target)});`;
  });

  body = body.replace(EXPORT_FN_RE, (whole, asyncKw, name) => {
    exported.add(name);
    return `${asyncKw || ''}function ${name}`;
  });

  body = body.replace(EXPORT_VAR_RE, (whole, kw, name) => {
    exported.add(name);
    return `${kw} ${name}`;
  });

  body = body.replace(EXPORT_CLASS_RE, (whole, name) => {
    exported.add(name);
    return `class ${name}`;
  });

  body = body.replace(EXPORT_LIST_RE, (whole, names) => {
    for (const raw of names.split(',')) {
      const parts = raw.trim().split(/\s+as\s+/);
      const name = (parts[1] || parts[0] || '').trim();
      if (name) exported.add(name);
    }
    return '';
  });

  if (/\bexport\b/.test(body)) {
    throw new Error(`[build] ${id} 里还有未处理的 export 语法`);
  }

  const list = [...exported];
  return (
    `__defs[${JSON.stringify(id)}] = function () {\n` +
    body.replace(/^/gm, '  ') +
    `\n  return { ${list.join(', ')} };\n};\n`
  );
}

function renderBundle() {
  const seen = new Set();
  const order = [];
  collect(ENTRY, seen, order);

  const modules = order.map(transform).join('\n');

  const bundle = `/* PokeTactics bundle —— 由 build.mjs 从 ${order.length} 个 ES Module 生成，请勿手改。
   修改源码后运行：node build.mjs（或 npm run build） */
(function () {
  'use strict';
  const __defs = {};
  const __cache = {};
  function __req(id) {
    if (Object.prototype.hasOwnProperty.call(__cache, id)) return __cache[id];
    const def = __defs[id];
    if (!def) throw new Error('[bundle] 缺少模块：' + id);
    const mod = def();
    __cache[id] = mod;
    return mod;
  }

${modules}
  __req(${JSON.stringify(ENTRY)});
})();
`;

  return { bundle, count: order.length };
}

function main() {
  const check = process.argv.includes('--check');
  const { bundle, count } = renderBundle();
  const path = join(root, OUT);
  const kb = (Buffer.byteLength(bundle, 'utf8') / 1024).toFixed(1);
  if (check) {
    const current = readFileSync(path, 'utf8').replace(/\r\n?/g, '\n');
    if (current !== bundle) {
      console.error(`✗ ${OUT} 与源码不一致（${count} 个模块，应为 ${kb} KB）`);
      process.exitCode = 1;
      return;
    }
    console.log(`✓ ${OUT} 与源码一致（${count} 个模块，${kb} KB）`);
    return;
  }
  writeFileSync(path, bundle, 'utf8');
  console.log(`✓ ${OUT}（${count} 个模块，${kb} KB）`);
}

main();
