const { test, expect } = require('@playwright/test');
const path = require('node:path');
const fs = require('node:fs');
const AxeBuilder = require('@axe-core/playwright').default;
test('read-only evaluation blocks accounts and records a real guest tour', async ({browser}) => {
    const directory = process.env.LIBRARYAPI_CAPTURE_MEDIA === '1'
        ? path.join(__dirname, '..', 'docs', 'demo') : path.join(__dirname, 'test-results', 'demo');
    fs.mkdirSync(directory, {recursive:true});
    const context = await browser.newContext({
        baseURL: process.env.LIBRARYAPI_BASE_URL || 'https://localhost:7443',
        ignoreHTTPSErrors: true, viewport: {width:1280,height:800},
        recordVideo: {dir:path.join(__dirname,'test-results','videos'),size:{width:1280,height:800}}
    });
    const page = await context.newPage();
    const video = page.video();
    try {
        await page.goto('/');
        await expect(page.getByRole('link',{name:'Read-only demo',exact:true})).toBeVisible();
        await expect(page.getByRole('link',{name:'Join the library'})).toHaveCount(0);
        await expect(page.getByRole('heading',{name:'Explore the Folio library.'})).toBeVisible();
        await expect(page.getByText('Ready to borrow',{exact:true})).toHaveCount(0);
        expect((await new AxeBuilder({page}).withTags(['wcag2a','wcag2aa','wcag21aa','wcag22aa']).analyze()).violations).toEqual([]);
        await page.waitForTimeout(2000); // Deliberate reading time for the recorded tour, not synchronisation.
        await page.getByRole('link',{name:'Explore the catalogue'}).click();
        await expect(page.locator('.book-card')).toHaveCount(12);
        await page.getByRole('searchbox',{name:'Search books'}).fill('database');
        await page.getByRole('combobox',{name:'Category',exact:true}).selectOption('Engineering');
        await page.getByRole('combobox',{name:'Author',exact:true}).selectOption('Folio Engineering');
        await page.getByLabel('Available only',{exact:true}).check();
        await page.getByRole('button',{name:'Search',exact:true}).click();
        await expect(page.locator('.book-card')).toHaveCount(1);
        await page.waitForTimeout(1500);
        await page.getByRole('link',{name:'Database Recovery Notes',exact:true}).click();
        await expect(page.getByText('Borrowing is disabled in this read-only evaluation demo.',{exact:true})).toBeVisible();
        await expect(page.getByRole('button',{name:'Borrow this book'})).toHaveCount(0);
        await page.waitForTimeout(2000);
        await page.goto('/register');
        await expect(page.getByRole('heading',{name:'Read-only evaluation'})).toBeVisible();
        await expect(page.locator('#account-form')).toHaveCount(0);
        expect((await page.request.post('/api/auth/register',{data:{}})).status()).toBe(403);
        for (const method of ['POST','PUT','PATCH','DELETE','OPTIONS','TRACE']) {
            expect((await page.request.fetch('/api/catalogue',{method})).status()).toBe(403);
        }
        for (const route of ['/dashboard','/profile','/history','/admin/users','/admin/inventory','/admin/loans']) {
            await page.goto(route);
            await expect(page.getByRole('heading',{name:'Read-only evaluation'})).toBeVisible();
        }
        for (const route of ['/api/admin/summary','/api/admin/users','/api/loans','/api/account']) {
            expect((await page.request.get(route)).status()).toBe(403);
        }
        await page.setViewportSize({width:390,height:844});
        await page.goto('/catalogue');
        await expect(page.locator('.book-card')).toHaveCount(12);
        expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBe(true);
        expect((await new AxeBuilder({page}).withTags(['wcag2a','wcag2aa','wcag21aa','wcag22aa']).analyze()).violations).toEqual([]);
        await page.screenshot({path:path.join(directory,'readonly-catalogue-mobile.png'),fullPage:true});
        await page.setViewportSize({width:1280,height:800});
        await page.goto('/help');
        await expect(page.getByRole('heading',{name:'Read-only evaluation'})).toBeVisible();
        await page.waitForTimeout(2500);
    } finally { await context.close(); }
    await video.saveAs(path.join(directory,'guest-tour.webm'));
});
