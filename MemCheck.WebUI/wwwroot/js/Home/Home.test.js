/** @jest-environment jsdom */

let home;
beforeAll(() => {
    window.Vue = {
        createApp(options) {
            home = options;
            return { mount: jest.fn() };
        },
    };
    require('./Home.js');
});

const fresh = { id: 'a', expiredCardCount: 0, unknownCardCount: 9 };
const due = { id: 'b', expiredCardCount: 1, unknownCardCount: 0 };
const complete = { id: 'c', expiredCardCount: 0, unknownCardCount: 0 };

test.each([
    [[fresh, due], due],
    [[complete, fresh], fresh],
    [[complete], undefined],
    [[], undefined],
])('suggests a session for %j', (userDecks, expected) => {
    expect(home.computed.suggestion.call({ allData: { userDecks } })).toBe(expected);
});

test('links the review session to the selected deck', () => {
    expect(home.methods.lessonUrl(due, 'Expired')).toBe('/Learn/Index?LearnMode=Expired&DeckId=b');
});

test('filters demo topics ignoring case and surrounding spaces', () => {
    const recommendedTagsForDemo = [{ tagName: 'Geography' }, { tagName: 'Astronomy' }];
    const state = { query: ' astro ', allData: { recommendedTagsForDemo } };
    expect(home.computed.topics.call(state)).toEqual([recommendedTagsForDemo[1]]);
    state.query = '';
    expect(home.computed.topics.call(state)).toEqual(recommendedTagsForDemo);
});

test('only bypasses the deck list for a single deck', () => {
    const onlyDeck = userDecks => home.computed.onlyDeck.call({ allData: { userDecks } });
    expect(onlyDeck([due])).toBe(due);
    expect(onlyDeck([complete])).toBe(complete);
    expect(onlyDeck([fresh, due])).toBeNull();
    expect(onlyDeck([])).toBeNull();
});
