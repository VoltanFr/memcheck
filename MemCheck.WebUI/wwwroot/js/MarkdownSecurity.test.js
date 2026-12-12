/** @jest-environment jsdom */
import showdown from '../lib/showdown/showdown.js';
import DOMPurify from '../lib/dompurify/purify.min.js';
import { convertMarkdown } from './MarkdownConversion.js';

jest.mock('./ImageDownloading.js', () => ({ downloadMissingImages: jest.fn() }));

const apps = {};
beforeAll(() => {
    Object.assign(window, { showdown, DOMPurify, vant: {} });
    document.body.innerHTML = '<div id="LearnMainDiv"></div><div id="DiscussionMainDiv"></div>';
    // Capture the real page methods without starting their network requests.
    window.Vue = {
        defineComponent: component => component,
        createApp: ({ methods }) => ({
            mount(selector) {
                const app = {};
                for (const [name, method] of Object.entries(methods))
                    app[name] = method.bind(app);
                apps[selector] = app;
                return app;
            },
        }),
    };
    require('./Learn/Learn.js');
    require('./Authoring/Discussion.js');
});

describe.each(['#LearnMainDiv', '#DiscussionMainDiv'])('%s Markdown', selector => {
    function render(text, images = []) {
        const app = apps[selector];
        const root = document.querySelector(selector);
        if (selector === '#LearnMainDiv') {
            app.currentCard = { frontSide: text, images, isInFrench: false };
            root.innerHTML = app.currentCardFrontSide();
        }
        else {
            app.images = images;
            root.innerHTML = app.renderedText(text);
        }
        return root;
    }

    test('removes active HTML and retains Markdown formatting', () => {
        const root = render('**safe** <script>bad()</script> <img src="x" onerror="bad()"> <svg onload="bad()"></svg>');
        expect(root.querySelector('script, svg, [onerror], [onload]')).toBeNull();
        expect(root.querySelector('strong').textContent).toBe('safe');
    });

    test('filters link protocols after HTML decoding', () => {
        const root = render('[bad](javascript:bad) <a href="java&#9;script:bad">bad</a> [file](file:///tmp/a) [data](data:text/html,bad) [web](https://example.org/) [mail](mailto:a@example.org) [local](/cards)');
        expect(Array.from(root.querySelectorAll('a[href]'), a => a.getAttribute('href')))
            .toEqual(['https://example.org/', 'mailto:a@example.org', '/cards']);
    });

    test('opens the loaded image after rerender without inline handlers', () => {
        const image = { name: 'Été', blob: 'data:image/png;base64,AAAA' };
        render('before');
        const root = render('![Mnesios:Été]', [image]);
        expect(root.querySelector('[onclick]')).toBeNull();
        const img = root.querySelector('img');
        expect(img.getAttribute('src')).toBe(image.blob);
        img.click();
        expect(apps[selector].currentFullScreenImage).toBe(image);
    });
});

test('conversion errors fall back to plain text', () => {
    const source = '<img src=x onerror="bad()">';
    const spy = jest.spyOn(showdown, 'Converter');
    try {
        spy.mockImplementation(() => { throw new Error('conversion failed'); });
        const root = document.createElement('div');
        root.innerHTML = convertMarkdown(source, false);
        expect(root.textContent).toBe(source);
    }
    finally {
        spy.mockRestore();
    }
});
