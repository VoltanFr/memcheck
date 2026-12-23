import { isValidDateTime } from '../Common.js';
import { dateTime } from '../Common.js';
import { tellAxiosError } from '../Common.js';
import { sleep } from '../Common.js';

const app = Vue.createApp({
    data() {
        return {
            answerVisible: false,
            loadFailed: false,
            allData: null, // HomeController.GetAllViewModel
            reload: false,
            dateTimeMinValue: '9999-12-31T23:59:59.9999999',
        };
    },
    async mounted() {
        await this.getAll();
    },
    beforeCreate() {
        this.dateTime = dateTime;
        this.isValidDateTime = isValidDateTime;
    },
    computed: {
        studyLinks() {
            // Home/GetAll only includes a link in the deck summaries when that mode has cards.
            const lines = this.allData.userDecks.flatMap(deck => deck.lines).join('');
            const summary = DOMPurify.sanitize(lines, { ALLOWED_TAGS: ['a'], ALLOWED_ATTR: ['href'], RETURN_DOM_FRAGMENT: true });
            const linkFor = mode => summary.querySelector(`a[href="/Learn/Index?LearnMode=${mode}"]`)?.getAttribute('href');
            return { review: linkFor('Expired'), discover: linkFor('Unknown') };
        },
    },
    methods: {
        safeSummary(html) {
            return DOMPurify.sanitize(html, { ALLOWED_TAGS: ['a'], ALLOWED_ATTR: ['href'] });
        },
        async getAll() {
            this.reload = false;
            this.loadFailed = false;
            await axios.get('/Home/GetAll')
                .then(result => {
                    this.allData = result.data;

                    if (this.allData.reloadWaitTime > 30000)
                        sleep(this.allData.reloadWaitTime).then(() => {
                            this.reload = true;
                        });
                })
                .catch(error => {
                    if (!this.allData) {
                        this.loadFailed = true;
                        return;
                    }
                    tellAxiosError(error);
                    sleep(600000).then(() => {
                        this.reload = true;
                    });
                });
        },
        showDebugInfo() {
            return false;
        },
    },
    watch: {
        reload: {
            handler: function reloadHandler() {
                if (this.reload)
                    this.getAll();
            }
        },
    },
});

app.mount('#HomeDiv');
