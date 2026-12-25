import { getCookie, setCookie } from '../Common.js';

const cookieName = 'learnCardTextScale';
const scales = [1, 1.2, 1.4];

export function setupCardTextSize(button, container) {
    if (!button)
        return;

    let index = Math.max(0, scales.indexOf(Number(getCookie(cookieName))));
    const label = button.getAttribute('aria-label');

    function applySize() {
        container.style.setProperty('--card-text-scale', scales[index]);
        button.title = `${label} (${scales[index] * 100}%)`;
        button.setAttribute('aria-label', button.title);
    }

    applySize();
    button.addEventListener('click', () => {
        index = (index + 1) % scales.length;
        applySize();
        setCookie(cookieName, scales[index], 365);
    });
}
