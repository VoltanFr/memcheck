axios.interceptors.request.use(config => {
    if (!['get', 'head', 'options', 'trace'].includes(config.method)
        && new URL(config.url, new URL(config.baseURL || document.baseURI, document.baseURI)).origin === window.location.origin) {
        config.headers.RequestVerificationToken = document.querySelector('meta[name="csrf-token"]').content;
    }
    return config;
});
