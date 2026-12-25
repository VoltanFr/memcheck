/** @jest-environment jsdom */
import { setupCardTextSize } from './CardTextSize.js';

function openPage(showBanner = false) {
    document.body.innerHTML = '<button aria-label="Change card text size"></button><div></div>';
    const button = document.querySelector('button');
    const container = document.querySelector('div');
    if (showBanner)
        document.body.insertAdjacentHTML('beforeend', '<div id="cookieConsent"></div>');
    setupCardTextSize(button, container);
    return { button, scale: () => container.style.getPropertyValue('--card-text-scale') };
}

afterEach(() => {
    document.cookie = 'learnCardTextScale=;max-age=0;path=/';
});

test('cycle through all three sizes and restore each choice on reopening Learn', () => {
    let page = openPage();
    expect(page.scale()).toBe('1');
    for (const scale of ['1.2', '1.4', '1']) {
        page.button.click();
        expect(page.scale()).toBe(scale);
        page = openPage();
        expect(page.scale()).toBe(scale);
        expect(page.button.getAttribute('aria-label')).toContain(`${Number(scale) * 100}%`);
    }
});

test('ignore an unsupported size', () => {
    document.cookie = 'learnCardTextScale=4;path=/';
    expect(openPage().scale()).toBe('1');
});

function acceptCookies() {
    const banner = document.getElementById('cookieConsent');
    banner.remove();
    banner.dispatchEvent(new Event('cookieConsentGranted'));
}

test('apply changes locally and persist only the latest choice when consent is granted', () => {
    const page = openPage(true);
    page.button.click();
    page.button.click();
    expect(page.scale()).toBe('1.4');
    expect(document.cookie).not.toContain('learnCardTextScale=');
    acceptCookies();
    expect(document.cookie).toContain('learnCardTextScale=1.4');
    page.button.click();
    expect(openPage().scale()).toBe('1');
});

test('ignore a previous preference while awaiting consent and leave it untouched without a new choice', () => {
    document.cookie = 'learnCardTextScale=1.4;path=/';
    const page = openPage(true);
    expect(page.scale()).toBe('1');
    acceptCookies();
    expect(document.cookie).toContain('learnCardTextScale=1.4');
});
