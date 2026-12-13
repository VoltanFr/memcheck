import { imageSizeSmall } from './Common.js';
import { imageSizeMedium } from './Common.js';
import { imageSizeBig } from './Common.js';

const charsAllowedInImageName = '[-\' _.();!@&=+$/%#a-zA-Z0-9\u00C0-\u017F]+'; // The last range is for accents. This information is duplicated in the C# class QueryValidationHelper
const imageDivCssClass = 'markdown-render-image-div';

export const markDownImageCssClassSmall = 'markdown-render-image-small';
export const markDownImageCssClassMedium = 'markdown-render-image-medium';
export const markDownImageCssClassBig = 'markdown-render-image-big';

function valueWithThousandSeparators(number) { // number is a string
    const value = Number(number);
    if (isNaN(value))
        return null;
    if (value === 0) // We don't want to transform '000' to '0', for example
        return null;
    if (value > -6000 && value < 2200) // This might be a year, which doesn't take a thousand separator
        return null;
    let result = value.toLocaleString('fr-FR');
    result = result.replace(/\s/g, '&nbsp;');
    return result;
}

function insertThousandSeparatorsWhenStartOfInput(wholeMatch, openingSquareBracket, number, _offset, _wholeInput) {
    const value = valueWithThousandSeparators(number);
    if (value === null)
        return wholeMatch;
    if (openingSquareBracket)
        return `${openingSquareBracket}${value}`;
    return value;
}

function insertThousandSeparatorsWhenBlankBefore(wholeMatch, separator, number, quote, _offset, _wholeInput) {
    if (quote)
        return wholeMatch;
    const value = valueWithThousandSeparators(number);
    if (value === null)
        return wholeMatch;
    return separator + value;
}

function replaceSpaceWithNbsp(wholeMatch, _spaceAndPunctuation, _space, punctuation, quote, _offset, _wholeInput) {
    if (quote)
        return wholeMatch;
    return `&nbsp;${punctuation}`;
}

function replaceNumberAndSpaceWithNbsp(wholeMatch, digit, _space, symbol, quote, _offset, _wholeInput) {
    if (quote)
        return wholeMatch;
    return `${digit}&nbsp;${symbol}`;
}

export function beautifyTextForFrench(src) {
    // This code is not very great: ideally, we should use a real parser to analyze the text
    // However, I don't have such an implementation now (and I suspect it would be near-impossible, since Markdown is quite ambiguous and not BNF).
    // Fortunately, we don't need to deal with all possible uses of Markdown, but only with MemCheck. So this implementation relies on the presence of a space char, which proves that we are not in an URL.

    let result = src;

    // The case of a link with two parts: [link_caption](url). In that case, the url is not to be modified, and the caption is to be treated as all other text
    result = result.replace(/(?<space_and_optional_open_parenth> \(?)(?<number>\d+)|(?<quote>`.+`)/g, insertThousandSeparatorsWhenBlankBefore);

    // Insert thousand separators when we find a number after an opening bracket, a space, a space and a parenthesis, or an opening bracket and a parenthesis
    result = result.replace(/(?<separator> |\[\(?)(?<number>\d+)|(?<quote>`.+`)/g, insertThousandSeparatorsWhenBlankBefore);

    // Insert thousand separators when we find a number at the begining of the text, with an optional opening square bracket before
    result = result.replace(/^(?<opening_sq_brcket>\[)?(?<number>\d+)/g, insertThousandSeparatorsWhenStartOfInput);

    // White space before punctuation becomes nbsp if not in quote
    result = result.replace(/(?<space_and_punctuation>(?<space> )(?<punctuation>\?|!|;|:))|(?<quote>`.+`)/g, replaceSpaceWithNbsp);

    // Digit and white space before unit becomes nbsp
    result = result.replace(/(?<symbol>\d)(?<space> )(?<unit>€|mm|cm|dm|m|km|l|L|hl|bar|h\/km²|°|%)|(?<quote>`.+`)/g, replaceNumberAndSpaceWithNbsp);

    return result;
}

function imageNameRegExp(size) {
    let sizePart;
    switch (size) {
        case imageSizeSmall: sizePart = ',size=small'; break;
        case imageSizeMedium: sizePart = ',size=medium'; break;
        case imageSizeBig: sizePart = ',size=big'; break;
        default: sizePart = ''; break;
    }
    const result = new RegExp(`(?<image>!\\[Mnesios:(?<imageName>${charsAllowedInImageName})${sizePart}\\])|(?<quote>\`([^\`]+)?\`)`, 'g');
    // console.log(result.source);
    return result;
}

function getMnesiosImageNamesFromSourceTextForSize(src, imageSize) {
    const arrayed = Array.from(src.matchAll(imageNameRegExp(imageSize)));
    const images = arrayed.filter(match => match.groups.imageName);
    return images.map(match => { return match.groups.imageName; });
}

export function clickedMarkdownImage(event, images) {
    if (event.target.matches?.(`.${imageDivCssClass} img`))
        return images?.find(image => image.name === event.target.alt);
    return undefined;
}

export function getMnesiosImageNamesFromSourceText(src) {
    // Image format in text: ![Mnesios:Image-name-without-space-or-comma,width=small|medium|big]
    // result is a Set of image names (string)

    let result = new Set();
    getMnesiosImageNamesFromSourceTextForSize(src, imageSizeSmall).forEach(item => result.add(item));
    getMnesiosImageNamesFromSourceTextForSize(src, imageSizeMedium).forEach(item => result.add(item));
    getMnesiosImageNamesFromSourceTextForSize(src, imageSizeBig).forEach(item => result.add(item));
    getMnesiosImageNamesFromSourceTextForSize(src).forEach(item => result.add(item));
    return result;
}

function escapeAttribute(value) {
    return value.replaceAll('&', '&amp;').replaceAll("'", '&#39;');
}

export function replaceMnesiosImagesWithBlobs(src, images) {
    function replaceImage(cssClass) {
        return (match, _image, name) => {
            if (!name)
                return match;
            const image = images.find(item => item.name === name);
            const blob = image ? image.blob || '' : 'image unknown';
            return `<div class='${imageDivCssClass}'><img src='${escapeAttribute(blob)}' alt='${escapeAttribute(name)}' class='${cssClass}'/></div>`;
        };
    }

    return src.replace(imageNameRegExp(), replaceImage(markDownImageCssClassMedium))
        .replace(imageNameRegExp(imageSizeMedium), replaceImage(markDownImageCssClassMedium))
        .replace(imageNameRegExp(imageSizeSmall), replaceImage(markDownImageCssClassSmall))
        .replace(imageNameRegExp(imageSizeBig), replaceImage(markDownImageCssClassBig));
}

export function convertMarkdown(src, beautifyForFrench, mnesiosImageDefinitions) {
    // mnesiosImageDefinitions is an array of {name: image name, blob: the blob to use a image definition}
    try {
        const textWithMnesiosImageBlobs = mnesiosImageDefinitions ? replaceMnesiosImagesWithBlobs(src, mnesiosImageDefinitions) : src;
        const beautifiedText = beautifyForFrench ? beautifyTextForFrench(textWithMnesiosImageBlobs) : textWithMnesiosImageBlobs;
        const converter = new showdown.Converter({ tables: true });
        converter.setOption('openLinksInNewWindow', 'true');
        converter.setOption('simplifiedAutoLink', 'true');
        converter.setOption('simpleLineBreaks', 'true');
        converter.setOption('noHeaderId', 'true');  // For size gain, even if minor
        return DOMPurify.sanitize(converter.makeHtml(beautifiedText), {
            ALLOWED_TAGS: ['a', 'blockquote', 'br', 'code', 'del', 'div', 'em', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6',
                'hr', 'img', 'li', 'ol', 'p', 'pre', 'span', 'strong', 'sub', 'sup', 'table', 'tbody', 'td', 'th', 'thead', 'tr', 'ul'],
            ALLOWED_ATTR: ['alt', 'class', 'href', 'rel', 'src', 'start', 'target', 'title'],
            ALLOW_DATA_ATTR: false,
            // Allow HTTP(S), email and relative paths. DOMPurify also permits data images on img.
            ALLOWED_URI_REGEXP: /^(?:(?:https?|mailto):|[^:/?#]*(?:[/?#]|$))/i,
        });
    }
    catch {
        return String(src).replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;');
    }
}
