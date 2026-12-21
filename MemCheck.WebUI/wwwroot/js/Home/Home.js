import { isValidDateTime } from '../Common.js';
import { dateTime } from '../Common.js';
import { tellAxiosError } from '../Common.js';
import { sleep } from '../Common.js';

function priority(deck) {
    if (deck.expiredCardCount)
        return 0;
    return deck.unknownCardCount ? 1 : 2;
}

function forecast(deck, labels) {
    return [
        { label: labels.expired, count: deck.expiredCardCount },
        { label: labels.hour, count: deck.expiringNextHourCount },
        { label: labels.day, count: deck.expiringFollowing24hCount },
        { label: labels.days, count: deck.expiringFollowing3DaysCount },
    ];
}

const app = Vue.createApp({
    data() {
        return {
            allData: null, // HomeController.GetAllViewModel
            reload: false,
            query: '',
            revealed: false,
        };
    },
    async mounted() {
        await this.getAll();
    },
    beforeCreate() {
        this.dateTime = dateTime;
    },
    computed: {
        onlyDeck() {
            return this.allData.userDecks.length === 1 ? this.allData.userDecks[0] : null;
        },
        sessions() {
            const labels = document.getElementById('HomeDiv').dataset;
            const formatter = new Intl.DateTimeFormat(document.documentElement.lang || undefined, {
                dateStyle: 'medium', timeStyle: 'short',
            });
            return this.allData.userDecks.map(deck => ({
                ...deck,
                nextExpiry: isValidDateTime(deck.nextExpiryUTCDate) ? formatter.format(new Date(deck.nextExpiryUTCDate)) : null,
                forecast: forecast(deck, labels),
            })).sort((a, b) => priority(a) - priority(b));
        },
        forecastPeak() {
            return Math.max(1, ...this.sessions.flatMap(deck => deck.forecast.map(row => row.count)));
        },
        topics() {
            const query = this.query.trim().toLocaleLowerCase();
            return this.allData.recommendedTagsForDemo.filter(tag => tag.tagName.toLocaleLowerCase().includes(query));
        },
    },
    methods: {
        lessonUrl(deck, mode) {
            return `/Learn/Index?LearnMode=${mode}&DeckId=${deck.id}`;
        },
        async getAll() {
            this.reload = false;
            await axios.get('/Home/GetAll')
                .then(result => {
                    this.allData = result.data;

                    if (this.allData.reloadWaitTime > 30000)
                        sleep(this.allData.reloadWaitTime).then(() => {
                            this.reload = true;
                        });
                })
                .catch(error => {
                    tellAxiosError(error);

                    const sleepTime = this.allData ? 600000 : 1000;

                    sleep(sleepTime).then(() => {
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
