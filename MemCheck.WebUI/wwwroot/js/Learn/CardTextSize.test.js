/** @jest-environment jsdom */
import { setupCardTextSize } from './CardTextSize.js';

function openPage() {
    document.body.innerHTML = '<button aria-label="Change card text size"></button><div></div>';
    const button = document.querySelector('button');
    const container = document.querySelector('div');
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
