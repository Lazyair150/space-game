import { runSelfTests, formatSelfTests } from '../src/selftest.js';

const report = runSelfTests();
console.log(formatSelfTests(report));
if (report.failed > 0) process.exit(1);
