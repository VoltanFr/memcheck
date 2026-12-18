axios.interceptors.request.use(config => {
    // AutoValidateAntiforgeryToken skips these methods, so avoid reading and sending the token.
    if (['get', 'head', 'options', 'trace'].includes(config.method))
        return config;

    const baseUrl = new URL(config.baseURL || document.baseURI, document.baseURI);
    if (new URL(config.url, baseUrl).origin === window.location.origin)
        config.headers.RequestVerificationToken = document.querySelector('meta[name="csrf-token"]').content;

    return config;
});
