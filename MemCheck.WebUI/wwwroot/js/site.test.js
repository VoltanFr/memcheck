/** @jest-environment jsdom */

test('a late form validator can reject a submission without locking the next attempt', () => {
    document.body.innerHTML = '<form data-submit-once><button type="submit">Login</button></form>';
    window.Vue = { createApp: () => ({ mount: () => {} }) };
    require('./site.js');

    const form = document.querySelector('form');
    const button = form.querySelector('button');
    const submit = () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    // Unobtrusive validation attaches to the form after the site module loads.
    form.addEventListener('submit', event => event.preventDefault(), { once: true });
    expect(submit()).toBe(false);
    expect(button.disabled).toBe(false);

    expect(submit()).toBe(true);
    expect(button.disabled).toBe(true);
    expect(submit()).toBe(false);
});
