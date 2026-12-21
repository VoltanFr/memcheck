import { BigSizeImage } from '../big-size-image.js';
import { TagButton } from '../TagButton.js';
import { CardRating } from '../CardRating.js';
import { isValidDateTime } from '../Common.js';
import { dateTime } from '../Common.js';
import { dateTimeWithTime } from '../Common.js';
import { emptyGuid } from '../Common.js';
import { imageSizeMedium } from '../Common.js';
import { toast } from '../Common.js';
import { tellAxiosError } from '../Common.js';
import { tellControllerSuccess } from '../Common.js';
import { base64FromBytes } from '../Common.js';
import { sleep } from '../Common.js';
import { pachAxios } from '../Common.js';
import { convertMarkdown } from '../MarkdownConversion.js';
import { getMnesiosImageNamesFromSourceText } from '../MarkdownConversion.js';
import { clickedMarkdownImage } from '../MarkdownConversion.js';

const learnModeExpired = 1;
const learnModeUnknown = 2;
const learnModeDemo = 3;
const maxCountOfCardsForDemo = 20;  // We stop when we have this count or more cards. Due to the downloading in batches, we will in fact have more. No problem with that.

const learnApp = Vue.createApp({
    components: {
        'van-button': globalThis.vant.Button,
        'van-popover': globalThis.vant.Popover,
        'van-rate': globalThis.vant.Rate,
        'big-size-image': BigSizeImage,
        'card-rating': CardRating,
        'tag-button': TagButton,
    },
    data() {
        return {
            showInfoPopover: false,
            showVisibilityPopover: false,
            heapInfoPopover: false,
            showMoveToHeapMenuPopover: false,
            userDecks: [],  // LearnController.UserDecksDeckViewModel
            activeDeck: null,  // LearnController.UserDecksViewModel
            singleDeckDisplay: false,
            focusMode: false,
            currentCard: null,    // LearnController.GetCardsCardViewModel
            backSideVisible: false,
            mountFinished: false,
            loading: false,
            currentFullScreenImage: null,   // An image entry of the `downloadedCards` array (see below for details)
            pendingMoveOperations: [],  // {deckId: Guid, cardId: Guid, targetHeap: int, manualMove: bool, nbAttempts: int}
            currentMovingCard: null,    // {deckId: Guid, cardId: Guid, targetHeap: int, manualMove: bool, nbAttempts: int}
            currentMovePromise: null, // promise
            pendingRatingOperations: [],  // {cardId: Guid, rating: int, nbAttempts: int}
            currentRatingPromise: null, // promise
            pendingNotificationRegistrations: [],  // {cardId: Guid, notify: bool}
            currentNotificationRegistrationPromise: null, // promise
            downloadedCards: [], // LearnController.GetCardsCardViewModel, to which we add an `images` field: in method `downloadCardsIfNeeded`, this field is setup as a list of object with a single field `name`. Each image is later completed (methods `spawnDownloadImageBlob` and `spawnDownloadImageDetails`). We use `cardIsReady`, to know if all the info has been downloaded for each image of a card.
            remainingCardsInLesson: null,
            mode: 'think',
            draft: '',
            strokes: [],
            pen: null,
            remembered: 0,
            missed: 0,
            recentAnswers: [],
            missedCards: [],
            practiceIndex: -1,
            practiceRevealed: false,
            demoSeen: [],
            cardDownloadOperation: null,
            currentImageLoadingPromise: null,
            currentImageDetailsLoadingPromise: null,
            userQuitAttemptDisplay: false,
            lastDownloadIsEmpty: false,
            additionalDebugInfo: null,
            learnMode: 0,   // can be learnModeExpired, learnModeUnknown, learnModeDemo
            tagIdForDemo: emptyGuid,
            reachedMaxCountOfCardsForDemo: false,
        };
    },
    computed: {
        answerCount() {
            return this.remembered + this.missed;
        },
        practiceCard() {
            return this.missedCards[this.practiceIndex];
        },
        hasDraft() {
            return (this.mode === 'write' && !!this.draft.trim()) || (this.mode === 'draw' && this.strokes.length > 0);
        },
        // Cache Markdown while the learner types or draws.
        frontHtml() {
            return this.currentCardFrontSide();
        },
        backHtml() {
            return this.currentCardBackSide();
        },
    },
    beforeCreate() {
        this.dateTime = dateTime;
        this.dateTimeWithTime = dateTimeWithTime;
    },
    async mounted() {
        try {
            window.addEventListener('beforeunload', this.onBeforeUnload);
            window.addEventListener('popstate', this.onPopState);
            window.addEventListener('keydown', this.onStudyKey);
            this.getLearnModeFromPageParameter();
            await this.getUserDecks();
            this.downloadCardsIfNeeded();
            if (this.cardDownloadOperation)
                await this.cardDownloadOperation;
            this.getCard();
        }
        finally {
            this.mountFinished = true;
        }
    },
    beforeUnmount() {
        window.removeEventListener('keydown', this.onStudyKey);
        document.getElementById('LearnMainDiv').removeEventListener('click', this.showImageFull);
        window.removeEventListener('popstate', this.onPopState);
        window.removeEventListener('beforeunload', this.onBeforeUnload);
    },
    methods: {
        getLearnModeFromPageParameter() {
            // There has to be a better way, but here's how I get a parameter passed to a page
            const wantedLearnMode = document.getElementById('LearnModeInput').value;
            if (wantedLearnMode === 'Expired') {
                this.learnMode = learnModeExpired;
                return;
            }
            if (wantedLearnMode === 'Unknown') {
                this.learnMode = learnModeUnknown;
                return;
            }
            if (wantedLearnMode === 'Demo') {
                this.tagIdForDemo = document.getElementById('TagIdInput').value;
                if (!this.tagIdForDemo) {
                    // Demo mode tag not received
                    window.location.href = '/Index';
                }
                this.learnMode = learnModeDemo;
                return;
            }
            window.location.href = '/Index';
        },
        rehearsing() {
            return this.learnMode === learnModeExpired;
        },
        learningUnknowns() {
            return this.learnMode === learnModeUnknown;
        },
        demoMode() {
            return this.learnMode === learnModeDemo;
        },
        async getUserDecks() {
            await axios.get('/Learn/UserDecks/')
                .then(result => {
                    if (!this.demoMode() && !result.data.userLoggedIn)
                        window.location.href = '/Identity/Account/Login';
                    this.userDecks = result.data.decks;
                    const requestedId = new URLSearchParams(window.location.search).get('DeckId');
                    if (!this.demoMode())
                        this.activeDeck = this.userDecks.length === 1 ? this.userDecks[0] : this.userDecks.find(deck => deck.deckId === requestedId) || '';
                    this.singleDeckDisplay = this.demoMode() || this.userDecks.length <= 1;
                })
                .catch(error => {
                    tellAxiosError(error, localized.FailedToGetUserDecks);
                    this.userDecks = [];
                });
        },
        getCard() {
            this.draft = '';
            this.strokes = [];
            this.pen = null;
            this.backSideVisible = false;
            this.currentCard = this.downloadedCards.find(card => this.cardIsReady(card));
            this.downloadedCards = this.downloadedCards.filter(card => card !== this.currentCard);
        },
        cardIsReady(card) { // card is an entry of downloadedCards
            // A card is ready when all its images have been loaded. For each image, we must have loaded the blob (method `spawnDownloadImageBlob`) and the details (method `spawnDownloadImageDetails`)
            // The details are a set of fields for each image, among which there is the field `imageId`
            return card.images.every(img => img.blob && img.imageId);
        },
        openDeckSettingsPage() {
            if (this.activeDeck)
                window.location.href = `/Decks/Settings?DeckId=${this.activeDeck.deckId}`;
        },
        changeMode(mode) {
            this.mode = mode;
            this.$nextTick(() => (this.$refs.draft || this.$refs.question)?.focus({ preventScroll: true }));
        },
        onStudyKey(event) {
            if (!this.currentCard || this.currentFullScreenImage || this.userQuitAttemptDisplay || event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey)
                return;
            if (this.showInfoPopover || this.showVisibilityPopover || this.heapInfoPopover || this.showMoveToHeapMenuPopover)
                return;
            if (event.target !== document.body && event.target !== this.$refs.question && event.target !== this.$refs.answer)
                return;
            if (!this.backSideVisible && event.key === ' ') {
                event.preventDefault();
                if (!event.repeat)
                    this.showBackSide();
            }
            else if (this.backSideVisible && !event.repeat && (event.key === '1' || event.key === '2'))
                this.grade(event.key === '2');
        },
        startStroke(event) {
            if (this.backSideVisible || this.pen !== null || event.button !== 0)
                return;
            this.pen = event.pointerId;
            event.currentTarget.setPointerCapture(this.pen);
            this.strokes.push('');
            this.extendStroke(event);
        },
        extendStroke(event) {
            if (this.pen !== event.pointerId || this.backSideVisible)
                return;
            const svg = event.currentTarget;
            const { x, y } = new DOMPoint(event.clientX, event.clientY).matrixTransform(svg.getScreenCTM().inverse());
            const point = `${Math.round(x)} ${Math.round(y)}`;
            const i = this.strokes.length - 1;
            this.strokes[i] += this.strokes[i] ? ` L${point}` : `M${point} l0 0`;
        },
        showBackSide() {
            this.pen = null;
            this.backSideVisible = true;
            this.$nextTick(() => this.$refs.answer?.focus());
        },
        grade(known) {
            if (!this.currentCard || !this.backSideVisible || (!this.activeDeck && !this.demoMode()))
                return;

            const { cardId, heapId } = this.currentCard;
            if (this.demoMode())
                this.demoSeen.push(cardId);
            else
                this.pendingMoveOperations.push({ deckId: this.activeDeck.deckId, cardId, targetHeap: known ? heapId + 1 : 0, manualMove: false, nbAttempts: 0 });

            this.recentAnswers = [...this.recentAnswers.slice(-9), known];
            if (known)
                this.remembered++;
            else {
                this.missed++;
                // Keep a short, in-memory practice set separate from scheduled reviews.
                const otherCards = this.missedCards.filter(card => card.cardId !== cardId);
                this.missedCards = [...otherCards.slice(-4), this.currentCard];
            }
            this.getCard();
            if (this.demoMode())
                this.updateRemainingCardsInLesson();
            this.$nextTick(() => {
                const question = this.$refs.question;
                if (question) {
                    (this.$refs.draft || question).focus({ preventScroll: true });
                    if (question.getBoundingClientRect().top < 0)
                        question.scrollIntoView({ block: 'center' });
                }
            });
        },
        practiceHtml(text) {
            return convertMarkdown(text, this.practiceCard.isInFrench, this.practiceCard.images);
        },
        editUrl() {
            return `/Authoring?CardId=${this.currentCard.cardId}&ReturnAddress=${window.location}`;
        },
        setImageDoesNotExist(image) { // image is an entry of the `downloadedCards` array
            if (image.description)
                image.description += ` - Image '${image.name}' does not exist`;
            else
                image.description = `Image '${image.name}' does not exist`;
            if (!image.source)
                image.source = `Image '${image.name}' does not exist`;
            image.blob = `Image '${image.name}' does not exist`;
            if (!image.imageId)
                image.imageId = -1;
        },
        spawnDownloadImageBlob(image) { // image is an entry of the `downloadedCards` array
            const request = { imageName: image.name, size: imageSizeMedium };
            this.currentImageLoadingPromise = axios.post('/Learn/GetImageByName/', request, { responseType: 'arraybuffer' })
                .then(result => {
                    image.blob = base64FromBytes(result.data);
                })
                .catch(async(error) => {
                    const imageDoesNotExistForSure = error?.response?.status === 404;
                    if (imageDoesNotExistForSure) {
                        this.setImageDoesNotExist(image);
                    }
                    else if (image.blobDownloadAttemptsCount && image.blobDownloadAttemptsCount > 5) {
                        if (image.description)
                            image.description += ' - Image blob load failure';
                        else
                            image.description = 'Image blob load failure';
                        image.blob = `Image blob load failure: ${image.name}`;
                    }
                    else {
                        if (image.blobDownloadAttemptsCount)
                            image.blobDownloadAttemptsCount++;
                        else
                            image.blobDownloadAttemptsCount = 1;
                        await sleep(image.blobDownloadAttemptsCount * 1000); // Before retrying
                    }
                })
                .then(() => {
                    if (!this.currentCard)
                        this.getCard();
                    this.currentImageLoadingPromise = null;
                });
        },
        spawnDownloadImageDetails(image) { // image is an entry of the `downloadedCards` array
            const request = { imageName: image.name };
            this.currentImageDetailsLoadingPromise = axios.post('/Media/GetImageMetadataFromName/', request)
                .then(result => {
                    image.imageId = result.data.imageId;
                    image.description = result.data.description;
                    image.source = result.data.source;
                    image.initialUploadUtcDate = result.data.initialUploadUtcDate;
                    image.initialVersionCreator = result.data.initialVersionCreator;
                    image.currentVersionUtcDate = result.data.currentVersionUtcDate;
                    image.currentVersionDescription = result.data.currentVersionDescription;
                    image.cardCount = result.data.cardCount;
                    image.originalImageContentType = result.data.originalImageContentType;
                    image.originalImageSize = result.data.originalImageSize;
                    image.smallSize = result.data.smallSize;
                    image.mediumSize = result.data.mediumSize;
                    image.bigSize = result.data.bigSize;
                })
                .catch(async(error) => {
                    const imageDoesNotExistForSure = error?.response?.status === 404;
                    if (imageDoesNotExistForSure) {
                        this.setImageDoesNotExist(image);
                    }
                    else if (image.detailsDownloadAttemptsCount && image.detailsDownloadAttemptsCount > 5) {
                        image.imageId = -1;
                        image.cardCount = 0;
                        if (image.description)
                            image.description += ' - Image details load failure';
                        else
                            image.description = 'Image details load failure';
                    }
                    else {
                        if (image.detailsDownloadAttemptsCount)
                            image.detailsDownloadAttemptsCount++;
                        else
                            image.detailsDownloadAttemptsCount = 1;
                        await sleep(image.detailsDownloadAttemptsCount * 1000); // Before retrying
                    }
                })
                .then(() => {
                    if (!this.currentCard)
                        this.getCard();
                    this.currentImageDetailsLoadingPromise = null;
                });
        },
        onCardRemoved() {
        },
        async removeCard() {
            if (confirm(this.currentCard.removeAlertMessage + dateTime(this.currentCard.addToDeckUtcTime))) {
                await axios.delete(`/Decks/RemoveCardFromDeck/${this.activeDeck.deckId}/${this.currentCard.cardId}`)
                    .then(result => {
                        this.getCard();
                        tellControllerSuccess(result);
                    })
                    .catch(error => {
                        tellAxiosError(error, localized.FailedToRemoveCardFromDeck);
                    });
            }
        },
        showImageFull(event) {
            const image = clickedMarkdownImage(event, (this.currentCard || this.practiceCard)?.images);
            if (!image)
                return;
            this.currentFullScreenImage = image;
            history.pushState('ShowingImageDetails', 'BackToCard');
        },
        handlePendingMoveOperations() {
            if (this.demoMode())
                return;
            if (!this.currentMovePromise && this.pendingMoveOperations.length > 0) {
                this.currentMovingCard = this.pendingMoveOperations.shift();

                const url = `/Learn/MoveCardToHeap/${this.currentMovingCard.deckId}/${this.currentMovingCard.cardId}/${this.currentMovingCard.targetHeap}/${this.currentMovingCard.manualMove}`;
                const timeOut = Math.min(60000, (this.currentMovingCard.nbAttempts + 1) * 1000);

                this.currentMovePromise = pachAxios(url, timeOut)
                    .then(() => {
                        this.currentMovePromise = null;
                        this.currentMovingCard = null;
                        this.updateRemainingCardsInLesson();
                    })
                    .catch(() => {
                        sleep(1000).then(() => {
                            this.currentMovePromise = null;
                            this.pendingMoveOperations.push({ deckId: this.currentMovingCard.deckId, cardId: this.currentMovingCard.cardId, targetHeap: this.currentMovingCard.targetHeap, manualMove: this.currentMovingCard.manualMove, nbAttempts: this.currentMovingCard.nbAttempts + 1 });
                            this.currentMovingCard = null;
                        });
                    });
            }
        },
        getCardsToExcludeForDownload() {
            let result = this.downloadedCards.map(card => card.cardId);
            if (this.currentMovePromise)
                result.push(this.currentMovingCard.cardId);
            if (this.currentCard)
                result.push(this.currentCard.cardId);
            result = result.concat(this.pendingMoveOperations.map(pendingMoveOperation => pendingMoveOperation.cardId));
            return result.concat(this.demoSeen);
        },
        downloadCardsIfNeeded() {
            if (this.demoMode() && this.reachedMaxCountOfCardsForDemo) {
                this.lastDownloadIsEmpty = true;
                this.updateRemainingCardsInLesson();
                return;
            }

            if ((this.demoMode() || this.activeDeck) && !this.cardDownloadOperation && this.downloadedCards.length < 30) {
                const excludedCardIds = this.getCardsToExcludeForDownload();

                const query = {
                    deckId: this.activeDeck ? this.activeDeck.deckId : this.tagIdForDemo,
                    learnMode: this.learnMode,
                    excludedCardIds: excludedCardIds,
                    currentCardCount: this.downloadedCards.length
                };

                this.cardDownloadOperation = axios.post('/Learn/GetCards', query)
                    .then(result => {
                        this.lastDownloadIsEmpty = result.data.cards.length === 0;

                        result.data.cards.forEach(downloadedCard => {
                            // We don't discover images in card text on server side because we want the same code to be used at card authoring time
                            downloadedCard.images = [];
                            downloadedCard.images = downloadedCard.images.concat([...getMnesiosImageNamesFromSourceText(downloadedCard.frontSide)].map(imageName => { return { name: imageName }; }));
                            downloadedCard.images = downloadedCard.images.concat([...getMnesiosImageNamesFromSourceText(downloadedCard.backSide)].map(imageName => { return { name: imageName }; }));
                            downloadedCard.images = downloadedCard.images.concat([...getMnesiosImageNamesFromSourceText(downloadedCard.additionalInfo)].map(imageName => { return { name: imageName }; }));
                            downloadedCard.images = downloadedCard.images.concat([...getMnesiosImageNamesFromSourceText(downloadedCard.references)].map(imageName => { return { name: imageName }; }));
                            this.downloadedCards.push(downloadedCard);
                        });

                        this.cardDownloadOperation = null;
                        if (this.mountFinished && !this.currentCard && this.downloadedCards.some(card => this.cardIsReady(card)))
                            this.getCard();
                        this.updateRemainingCardsInLesson();
                    })
                    .catch(() => {
                        sleep(1000).then(() => {
                            this.cardDownloadOperation = null;  // Thanks to the watcher on cardDownloadOperation, a new download will be spawned
                        });
                    });
            }
        },
        downloadImagesIfNeeded() {
            for (let cardIndex = 0; !this.currentImageLoadingPromise && cardIndex < this.downloadedCards.length; cardIndex++) {
                const card = this.downloadedCards[cardIndex];
                for (let imageIndex = 0; !this.currentImageLoadingPromise && imageIndex < card.images.length; imageIndex++) {
                    if (!card.images[imageIndex].blob)
                        this.spawnDownloadImageBlob(card.images[imageIndex]);
                }
            }
            for (let cardIndex = 0; !this.currentImageDetailsLoadingPromise && cardIndex < this.downloadedCards.length; cardIndex++) {
                const card = this.downloadedCards[cardIndex];
                for (let imageIndex = 0; !this.currentImageDetailsLoadingPromise && imageIndex < card.images.length; imageIndex++) {
                    if (!card.images[imageIndex].imageId)
                        this.spawnDownloadImageDetails(card.images[imageIndex]);
                }
            }
        },
        preventQuittingPage() {
            return !this.canExitPageSafely();
        },
        onBeforeUnload(event) {
            if (!this.canExitPageSafely()) {
                this.userQuitAttemptDisplay = true;
                event.returnValue = 'Sure you want to lose your edits?';
                return 'Some saving operations are not finished';   // Message will not display on modern browers, but a fixed message will be displayed
            }
            return null;
        },
        onPopState() {
            this.currentFullScreenImage = null;
        },
        closeFullScreenImage() {
            window.history.back();
        },
        showDebugInfo() {
            return this.userDecks.length > 0 && this.userDecks[0].showDebugInfo;
        },
        currentCardHasAdditionalSide() {
            return this.currentCard.additionalInfo;
        },
        currentCardHasReferences() {
            return this.currentCard.references;
        },
        moveToHeap(targetHeap) {    // GetCardsHeapModel
            const alertMesg = `${targetHeap.moveToAlertMessage} ${dateTime(targetHeap.expiryUtcDate)}.`;
            if (confirm(alertMesg)) {
                this.pendingMoveOperations.push({ deckId: this.activeDeck.deckId, cardId: this.currentCard.cardId, targetHeap: targetHeap.heapId, manualMove: true, nbAttempts: 0 });
                this.getCard();
            }
            this.showMoveToHeapMenuPopover = false;
            this.heapInfoPopover = false;
        },
        enqueueRatingUpload(rating) {
            this.pendingRatingOperations.push({ cardId: this.currentCard.cardId, rating, nbAttempts: 0 });
        },
        canExitPageSafely() {
            let result = this.pendingMoveOperations.length === 0;
            result = result && !this.currentMovePromise;
            result = result && this.pendingRatingOperations.length === 0;
            result = result && !this.currentRatingPromise;
            result = result && this.pendingNotificationRegistrations.length === 0;
            result = result && !this.currentNotificationRegistrationPromise;
            return result;
        },
        handlePendingRatingOperations() {
            if (!this.currentRatingPromise && this.pendingRatingOperations.length > 0) {
                const ratingOperation = this.pendingRatingOperations.shift();

                if (this.demoMode())
                    return;

                const url = `/Learn/SetCardRating/${ratingOperation.cardId}/${ratingOperation.rating}`;
                const timeOut = Math.min(60000, (ratingOperation.nbAttempts + 1) * 1000);

                this.currentRatingPromise = pachAxios(url, timeOut)
                    .then(() => {
                        this.currentRatingPromise = null;
                        if (this.currentCard?.cardId === ratingOperation.cardId && this.currentCard.currentUserRating === ratingOperation.rating)
                            toast(`${ratingOperation.rating}/5`, localized.RatingSaved, true);
                    }, () => {
                        sleep(1000).then(() => {
                            this.currentRatingPromise = null;
                            this.pendingRatingOperations.push({ cardId: ratingOperation.cardId, rating: ratingOperation.rating, nbAttempts: ratingOperation.nbAttempts + 1 });
                        });
                    });
            }
        },
        currentCardFrontSide() {
            return convertMarkdown(this.currentCard.frontSide, this.currentCard.isInFrench, this.currentCard.images);
        },
        currentCardBackSide() {
            return convertMarkdown(this.currentCard.backSide, this.currentCard.isInFrench, this.currentCard.images);
        },
        currentCardAdditionalInfo() {
            return convertMarkdown(this.currentCard.additionalInfo, this.currentCard.isInFrench, this.currentCard.images);
        },
        currentCardReferences() {
            return convertMarkdown(this.currentCard.references, this.currentCard.isInFrench, this.currentCard.images);
        },
        unregisterForNotif() {
            this.currentCard.registeredForNotifications = false;
            this.enqueueNotificationRegistrationChange();
        },
        registerForNotif() {
            this.currentCard.registeredForNotifications = true;
            this.enqueueNotificationRegistrationChange();
        },
        enqueueNotificationRegistrationChange() {
            this.pendingNotificationRegistrations.push({ cardId: this.currentCard.cardId, notify: this.currentCard.registeredForNotifications });
        },
        handlePendingNotificationRegistrations() {
            if (!this.currentNotificationRegistrationPromise && this.pendingNotificationRegistrations.length > 0) {
                const operation = this.pendingNotificationRegistrations.shift();

                this.currentNotificationRegistrationPromise = axios.patch(`/Learn/SetCardNotificationRegistration/${operation.cardId}/${operation.notify}`)
                    .then(() => {
                        this.currentNotificationRegistrationPromise = null;
                    })
                    .catch(() => {
                        sleep(1000).then(() => {
                            this.currentNotificationRegistrationPromise = null;
                            this.pendingNotificationRegistrations.push(operation);
                        });
                    });
            }
        },
        bigSizeImageLabelsLocalizer() {
            return localized;
        },
        onRatingChange(newValue) {
            this.enqueueRatingUpload(newValue);
        },
        updateRemainingCardsInLesson() {
            if (!this.activeDeck) {
                this.remainingCardsInLesson = this.downloadedCards.length + (this.currentCard ? 1 : 0);
                return;
            }
            const query = {
                deckId: this.activeDeck.deckId,
                learnModeIsUnknown: this.learningUnknowns(),
            };

            axios.post('/Learn/GetRemainingCardsInLesson', query)
                .then(result => {
                    this.remainingCardsInLesson = result.data.remainingCardsInLesson;
                })
                .catch(() => { });
        },
        chooseDeck(id) {
            const url = new URL(window.location.href);
            url.searchParams.set('DeckId', id);
            window.location.assign(url);
        },
        offerDeckChoice() {
            return !this.demoMode() && !this.singleDeckDisplay;
        },
        showEditButton() {
            return !this.demoMode();
        },
        showRemoveButton() {
            return !this.demoMode();
        },
        showFilteringButton() {
            return !this.demoMode();
        },
        showLastLearnDate() {
            return !this.demoMode() && isValidDateTime(this.currentCard.lastLearnUtcTime);
        },
        showDateAddedInDeck() {
            return !this.demoMode();
        },
        showNotificationRegistration() {
            return !this.demoMode();
        },
        showTimesInNotLearnedHeap() {
            return !this.demoMode();
        },
        showBiggestHeapReached() {
            return !this.demoMode();
        },
        showMoveToHeapMenu() {
            return !this.demoMode();
        },
        showRatingReadonly() {
            return this.demoMode();
        },
        discussionUrl() {
            return `/Authoring/Discussion?CardId=${this.currentCard.cardId}`;
        },
        showDiscussionLink() {
            return !this.demoMode();
        },
        latestDiscussionInfo() {
            if (isValidDateTime(this.currentCard.latestDiscussionEntryCreationUtcDate))
                return `${localized.LatestDiscussionEntryCreationDate} ${dateTime(this.currentCard.latestDiscussionEntryCreationUtcDate)}`;
            return `${localized.EmptyDiscussionPageInfo}`;
        },
    },
    watch: {
        pendingMoveOperations: {
            handler: function pendingMoveOperationsHandler() {
                this.handlePendingMoveOperations();
            },
            deep: true
        },
        currentMovePromise: {
            handler: function currentMovePromiseHandler() {
                this.handlePendingMoveOperations();
            },
        },
        downloadedCards: {
            handler: function downloadedCardsHandler() {
                if (this.demoMode() && this.downloadedCards.length + this.demoSeen.length + (this.currentCard ? 1 : 0) >= maxCountOfCardsForDemo)
                    this.reachedMaxCountOfCardsForDemo = true;
                this.downloadCardsIfNeeded();
                this.downloadImagesIfNeeded();
            },
            deep: true
        },
        cardDownloadOperation: {
            handler: function cardDownloadOperationHandler() {
                if (!this.lastDownloadIsEmpty)
                    this.downloadCardsIfNeeded();
            },
        },
        currentImageLoadingPromise: {
            handler: function currentImageLoadingPromiseHandler() {
                this.downloadImagesIfNeeded();
            },
        },
        currentImageDetailsLoadingPromise: {
            handler: function currentImageDetailsLoadingPromiseHandler() {
                this.downloadImagesIfNeeded();
            },
        },
        pendingRatingOperations: {
            handler: function pendingRatingOperationsHandler() {
                this.handlePendingRatingOperations();
            },
            deep: true
        },
        currentRatingPromise: {
            handler: function currentRatingPromiseHandler() {
                this.handlePendingRatingOperations();
            },
        },
        pendingNotificationRegistrations: {
            handler: function pendingNotificationRegistrationsHandler() {
                this.handlePendingNotificationRegistrations();
            },
            deep: true
        },
        currentNotificationRegistrationPromise: {
            handler: function currentNotificationRegistrationPromiseHandler() {
                this.handlePendingNotificationRegistrations();
            },
        },
    },
});

const learnAppInstance = learnApp.mount('#LearnMainDiv');
document.getElementById('LearnMainDiv').addEventListener('click', learnAppInstance.showImageFull); // Register one single listener for all images
