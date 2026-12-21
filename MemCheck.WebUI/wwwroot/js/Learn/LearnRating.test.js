/** @jest-environment jsdom */
import { pachAxios, toast } from '../Common.js';

jest.mock('../Common.js', () => ({ pachAxios: jest.fn(), toast: jest.fn() }));

let methods;
beforeAll(() => {
    document.body.innerHTML = '<div id="LearnMainDiv"></div>';
    window.localized = { RatingSaved: 'Rating saved' };
    window.vant = {};
    window.Vue = {
        defineComponent: component => component,
        createApp(options) {
            methods = options.methods;
            return { mount: () => methods };
        },
    };
    require('./Learn.js');
});

test.each([true, false])('confirm a saved rating only while the same card is visible (%s)', async stillVisible => {
    toast.mockClear();
    pachAxios.mockResolvedValueOnce({});
    const app = {
        ...methods,
        currentCard: { cardId: 'first', currentUserRating: 4 },
        pendingRatingOperations: [],
    };
    app.onRatingChange(4);
    app.handlePendingRatingOperations();
    expect(pachAxios).toHaveBeenCalledWith('/Learn/SetCardRating/first/4', 1000);
    expect(toast).not.toHaveBeenCalled();
    if (!stillVisible)
        app.currentCard = { cardId: 'second', currentUserRating: 4 };
    await app.currentRatingPromise;
    if (stillVisible)
        expect(toast).toHaveBeenCalledWith('4/5', 'Rating saved', true);
    else
        expect(toast).not.toHaveBeenCalled();
});
