import { tellAxiosError } from './Common.js';

test('Axios failures use the Vant 4 toast API', () => {
    const showToast = jest.fn();
    globalThis.vant = { showToast };
    try {
        tellAxiosError(new Error('Move failed'));
        expect(showToast).toHaveBeenCalledWith(expect.objectContaining({
            message: '<strong>Failure</strong><br/>Move failed',
            icon: 'fire',
            type: 'html',
        }));
    }
    finally {
        delete globalThis.vant;
    }
});
