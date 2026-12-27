import { getCookie, setCookie } from '../Common.js';

const cookieName = 'learnCardTextScale';
const scales = [1, 1.2, 1.4];

export function setupCardTextSize(button, container) {
    if (!button)
        return;

    const consentBanner = document.getElementById('cookieConsent');
    let canPersist = !consentBanner;
    let index = canPersist ? Math.max(0, scales.indexOf(Number(getCookie(cookieName)))) : 0;
    let changed = false;
    const letters = button.querySelectorAll('span > span');
    const label = button.getAttribute('aria-label');

    function applySize() {
        container.style.setProperty('--card-text-scale', scales[index]);
        letters.forEach((letter, position) => letter.classList.toggle('is-current', position === index));
        button.title = `${label} (${scales[index] * 100}%)`;
        button.setAttribute('aria-label', button.title);
    }

    consentBanner?.addEventListener('cookieConsentGranted', () => {
        canPersist = true;
        if (changed)
            setCookie(cookieName, scales[index], 365);
    }, { once: true });

    applySize();
    button.addEventListener('click', () => {
        index = (index + 1) % scales.length;
        applySize();
        changed = true;
        if (canPersist)
            setCookie(cookieName, scales[index], 365);
    });
}
