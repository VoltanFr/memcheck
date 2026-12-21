/** @jest-environment jsdom */

let options;
let session;

beforeAll(() => {
    window.vant = {};
    document.body.innerHTML = '<div id="LearnMainDiv"></div>';
    window.Vue = {
        defineComponent: component => component,
        createApp(component) {
            options = component;
            return { mount: () => component.methods };
        },
    };
    require('./Learn.js');
});

beforeEach(() => {
    session = {
        ...options.data(),
        ...options.methods,
        $nextTick: jest.fn(),
        $refs: {},
        activeDeck: { deckId: 'math' },
        learnMode: 1,
        downloadedCards: Array.from({ length: 12 }, (_, cardId) => ({ cardId, heapId: 3, images: [] })),
    };
    session.getCard();
});

test.each([[true, 4], [false, 0]])('schedules a revealed answer once and clears the draft (known = %s)', (known, targetHeap) => {
    session.draft = '42';
    session.strokes = ['M1 1'];
    session.grade(known);
    expect(session.pendingMoveOperations).toEqual([]);
    session.showBackSide();
    session.grade(known);
    session.grade(known);
    expect(session.pendingMoveOperations).toEqual([{ cardId: 0, deckId: 'math', targetHeap, manualMove: false, nbAttempts: 0 }]);
    expect(session.currentCard.cardId).toBe(1);
    expect(session.draft).toBe('');
    expect(session.strokes).toEqual([]);
    expect(session.backSideVisible).toBe(false);
});

test('keeps only ten recent results and five misses for local practice', () => {
    for (let i = 0; i < 12; i++) {
        session.showBackSide();
        session.grade(i % 2 === 0);
    }
    expect(session.remembered).toBe(6);
    expect(session.missed).toBe(6);
    expect(session.recentAnswers).toEqual([true, false, true, false, true, false, true, false, true, false]);
    expect(session.missedCards.map(card => card.cardId)).toEqual([3, 5, 7, 9, 11]);
    session.practiceIndex = 0;
    session.practiceRevealed = true;
    expect(options.computed.practiceCard.call(session).cardId).toBe(3);
    session.grade(true);
    expect(session.pendingMoveOperations).toHaveLength(12);
});

test('demo answers never schedule a move and exclude seen cards from future requests', () => {
    session.learnMode = 3;
    session.activeDeck = null;
    session.showBackSide();
    session.grade(false);
    expect(session.pendingMoveOperations).toEqual([]);
    expect(session.getCardsToExcludeForDownload()).toContain(0);
    expect(session.remainingCardsInLesson).toBe(11);
});

test('shortcuts leave typing, held keys and image viewing alone', () => {
    const key = { key: ' ', target: document.body, preventDefault: jest.fn() };
    session.onStudyKey({ ...key, target: document.createElement('textarea') });
    expect(session.backSideVisible).toBe(false);
    session.onStudyKey(key);
    expect(session.backSideVisible).toBe(true);
    session.onStudyKey({ ...key, key: '2', repeat: true });
    session.currentFullScreenImage = {};
    session.onStudyKey({ ...key, key: '2' });
    expect(session.remembered).toBe(0);
    session.currentFullScreenImage = null;
    session.onStudyKey({ ...key, key: '2' });
    expect(session.remembered).toBe(1);
});
