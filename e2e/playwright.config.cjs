const { defineConfig } = require('@playwright/test');
module.exports = defineConfig({
    testDir: '.', testMatch: process.env.LIBRARYAPI_READ_ONLY_TEST ? '**/readonly.spec.cjs' : '**/library.spec.cjs', fullyParallel: false, workers: 1,
    timeout: 45000, retries: 0, reporter: [['list'], ['json', { outputFile: 'test-results/results.json' }]],
    use: { baseURL: process.env.LIBRARYAPI_BASE_URL || 'https://localhost:7443',
        ignoreHTTPSErrors: true, viewport: { width: 1440, height: 1000 }, trace: 'off' },
    projects: [{ name: 'chromium', use: { browserName: 'chromium' } }]
});
