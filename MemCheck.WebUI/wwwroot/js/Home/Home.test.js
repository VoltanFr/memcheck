/** @jest-environment jsdom */

let home;
beforeAll(() => {
    document.body.innerHTML = '<div id="HomeDiv" data-expired="Due" data-hour="Hour" data-day="Day" data-days="Days"></div>';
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

function sessions(userDecks) {
    return home.computed.sessions.call({ allData: { userDecks } });
}

test('puts overdue decks ahead of new cards and completed decks without changing the source order', () => {
    const decks = [fresh, complete, due];
    expect(sessions(decks).map(deck => deck.id)).toEqual(['b', 'a', 'c']);
    expect(decks).toEqual([fresh, complete, due]);
    expect(sessions([])).toEqual([]);
});

test('shows the next expiry alongside overdue cards and preserves every forecast interval', () => {
    const deck = {
        ...due,
        nextExpiryUTCDate: '2027-01-02T03:04:05Z',
        expiringNextHourCount: 0,
        expiringFollowing24hCount: 9,
        expiringFollowing3DaysCount: 4,
    };
    const result = sessions([deck, { ...deck, id: 'd', expiredCardCount: 12 }]);
    expect(result[0].nextExpiry).toBeTruthy();
    expect(result[0].forecast).toEqual([
        { label: 'Due', count: 1 },
        { label: 'Hour', count: 0 },
        { label: 'Day', count: 9 },
        { label: 'Days', count: 4 },
    ]);
    expect(home.computed.forecastPeak.call({ sessions: result })).toBe(12);
});

test('handles a deck with no scheduled expiry or upcoming cards', () => {
    const result = sessions([{
        ...fresh,
        nextExpiryUTCDate: '9999-12-31T23:59:59.9999999',
        expiringNextHourCount: 0,
        expiringFollowing24hCount: 0,
        expiringFollowing3DaysCount: 0,
    }]);
    expect(result[0].nextExpiry).toBeNull();
    expect(home.computed.forecastPeak.call({ sessions: result })).toBe(1);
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
