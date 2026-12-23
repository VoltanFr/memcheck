/** @jest-environment jsdom */
import DOMPurify from '../../lib/dompurify/purify.min.js';

let studyLinks;
beforeAll(() => {
    window.DOMPurify = DOMPurify;
    window.Vue = {
        createApp(options) {
            studyLinks = options.computed.studyLinks;
            return { mount: () => {} };
        },
    };
    require('./Home.js');
});

const review = '/Learn/Index?LearnMode=Expired';
const discover = '/Learn/Index?LearnMode=Unknown';
const due = `<a href="${review}">Une carte expirée</a>`;
const fresh = `<a href="${discover}">3 new cards</a>`;

test.each([
    ['only due cards', [[due]], review, undefined],
    ['only new cards', [[fresh]], undefined, discover],
    ['both modes in one deck', [[fresh, due]], review, discover],
    ['different decks', [[fresh], [due]], review, discover],
    ['no study links', [['No expired cards', '<a href="/Search/Index">Find cards</a>']], undefined, undefined],
])('home study links with %s', (_case, summaries, expectedReview, expectedDiscover) => {
    const userDecks = summaries.map(lines => ({ lines }));
    expect(studyLinks.call({ allData: { userDecks } })).toStrictEqual({ review: expectedReview, discover: expectedDiscover });
});
