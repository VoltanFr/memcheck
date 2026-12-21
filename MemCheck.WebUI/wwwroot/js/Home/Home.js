import { isValidDateTime } from '../Common.js';
import { dateTime } from '../Common.js';
import { tellAxiosError } from '../Common.js';
import { sleep } from '../Common.js';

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
        this.isValidDateTime = isValidDateTime;
    },
    computed: {
        onlyDeck() {
            return this.allData.userDecks.length === 1 ? this.allData.userDecks[0] : null;
        },
        suggestion() {
            const decks = this.allData.userDecks;
            return decks.find(deck => deck.expiredCardCount) || decks.find(deck => deck.unknownCardCount);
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
