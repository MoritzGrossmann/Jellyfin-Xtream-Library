// Copyright (C) 2026  Roland Breitschaft
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

// The Category Mapping tab: which categories it lists, how the notes typed into its rows are
// merged into what is stored, and how the rows are carried onto the right provider.
//
// This pins the decisions. What the browser then draws from them is not covered here (there is
// no DOM in this harness), see "What the config page tests can and cannot catch" in CLAUDE.md.

'use strict';

const test = require('node:test');
const assert = require('node:assert');
const fs = require('node:fs');
const { CONFIG_PATH, loadConfig, element, withDocument } = require('./helpers/config-harness');

const NETFLIX = 'a'.repeat(32);
const JOYN = 'b'.repeat(32);

const categories = [
    { CategoryId: 1, CategoryName: 'One' },
    { CategoryId: 2, CategoryName: 'Two' },
    { CategoryId: 3, CategoryName: 'Three' },
];

const ids = (list) => list.map((c) => c.CategoryId);

test('effectiveCategories follows the rules the sync uses', async (t) => {
    const config = loadConfig();

    await t.test('Include with nothing ticked lists nothing, although the sync would take every category', () => {
        assert.deepStrictEqual(
            ids(config.effectiveCategories(categories, { folderMode: 'Single', mode: 'Include', ids: [] })),
            []);
    });

    await t.test('Include lists the ticked ones', () => {
        assert.deepStrictEqual(
            ids(config.effectiveCategories(categories, { folderMode: 'Single', mode: 'Include', ids: [2] })),
            [2]);
    });

    await t.test('Exclude lists all but the ticked ones', () => {
        assert.deepStrictEqual(
            ids(config.effectiveCategories(categories, { folderMode: 'Single', mode: 'Exclude', ids: [2] })),
            [1, 3]);
    });

    await t.test('Exclude with nothing ticked lists nothing as well: nothing was selected', () => {
        assert.deepStrictEqual(
            ids(config.effectiveCategories(categories, { folderMode: 'Single', mode: 'Exclude', ids: [] })),
            []);
    });

    await t.test('Multiple folders lists exactly the assigned categories, and none when none are', () => {
        assert.deepStrictEqual(
            ids(config.effectiveCategories(categories, { folderMode: 'Multiple', mode: 'Include', ids: [1, 3] })),
            [1, 3]);
        assert.deepStrictEqual(
            ids(config.effectiveCategories(categories, { folderMode: 'Multiple', mode: 'Include', ids: [] })),
            []);
    });

    await t.test('Multiple folders ignores Exclude, as the sync does', () => {
        assert.deepStrictEqual(
            ids(config.effectiveCategories(categories, { folderMode: 'Multiple', mode: 'Exclude', ids: [1] })),
            [1]);
    });

    await t.test('no categories loaded lists nothing', () => {
        assert.deepStrictEqual(config.effectiveCategories(undefined, { folderMode: 'Single', mode: 'Include', ids: [] }), []);
    });
});

test('mergeCategoryMappings', async (t) => {
    const config = loadConfig();
    const row = (overrides) => Object.assign({
        ContentType: 'Movie', CategoryId: 1, VodProviderId: '', Country: '', Language: '', Tags: '', Notes: '',
    }, overrides);

    await t.test('a row replaces the stored entry of the same category', () => {
        const result = config.mergeCategoryMappings(
            [row({ VodProviderId: NETFLIX, Country: 'DE' })],
            [row({ VodProviderId: JOYN, Country: 'AT' })],
            [NETFLIX, JOYN]);
        assert.deepStrictEqual(result.map((m) => [m.VodProviderId, m.Country]), [[JOYN, 'AT']]);
    });

    await t.test('entries for categories that are not on the page are kept', () => {
        const result = config.mergeCategoryMappings(
            [row({ CategoryId: 9, VodProviderId: NETFLIX })],
            [row({ CategoryId: 1, VodProviderId: JOYN })],
            [NETFLIX, JOYN]);
        assert.deepStrictEqual(result.map((m) => m.CategoryId).sort(), [1, 9]);
    });

    await t.test('a movie and a series category with the same id are two entries', () => {
        const result = config.mergeCategoryMappings(
            [],
            [row({ ContentType: 'Movie', VodProviderId: NETFLIX }), row({ ContentType: 'Series', VodProviderId: JOYN })],
            [NETFLIX, JOYN]);
        assert.strictEqual(result.length, 2);
    });

    await t.test('an entry with nothing filled in is not stored, which is also how a row is cleared', () => {
        const result = config.mergeCategoryMappings([row({ Country: 'DE' })], [row({ Country: '   ' })], []);
        assert.deepStrictEqual(result, []);
    });

    await t.test('a service that no longer exists is dropped but the rest of the entry stays', () => {
        const result = config.mergeCategoryMappings([], [row({ VodProviderId: JOYN, Tags: 'docu' })], [NETFLIX]);
        assert.strictEqual(result.length, 1);
        assert.strictEqual(result[0].VodProviderId, '');
        assert.strictEqual(result[0].Tags, 'docu');
    });

    await t.test('a service id that no longer exists on its own removes the entry', () => {
        assert.deepStrictEqual(config.mergeCategoryMappings([row({ VodProviderId: JOYN })], [], [NETFLIX]), []);
    });

    await t.test('text is trimmed and an entry from an older config without the field is tolerated', () => {
        const result = config.mergeCategoryMappings(undefined, [row({ Notes: '  hello ', Tags: ' a, b ' })], []);
        assert.strictEqual(result[0].Notes, 'hello');
        assert.strictEqual(result[0].Tags, 'a, b');
    });

    await t.test('a row with an unreadable category id is skipped', () => {
        assert.deepStrictEqual(config.mergeCategoryMappings([], [row({ CategoryId: NaN, Notes: 'x' })], []), []);
    });
});

test('newVodProviderId is what the server accepts', () => {
    const config = loadConfig();
    const seen = new Set();
    for (let i = 0; i < 50; i++) {
        const id = config.newVodProviderId();
        assert.match(id, /^[0-9a-f]{32}$/);
        seen.add(id);
    }

    assert.strictEqual(seen.size, 50);
});

/** A category row as renderCategoryMappings draws it, as far as readCategoryMappingRows reads it. */
function rowElement(contentType, categoryId, fields) {
    return element({
        getAttribute: (attr) => ({ 'data-content-type': contentType, 'data-category-id': String(categoryId) })[attr] || null,
        querySelector: (selector) => {
            const key = { '.cm-provider': 'VodProviderId', '.cm-country': 'Country', '.cm-language': 'Language', '.cm-tags': 'Tags', '.cm-notes': 'Notes' }[selector];
            return key ? element({ value: fields[key] || '' }) : null;
        },
    });
}

test('syncCategoryMappingsFromUI', async (t) => {
    await t.test('writes the rows onto the active provider only', () => {
        const config = loadConfig();
        config.vodProviders = [{ Id: NETFLIX, Name: 'Netflix', IconVersion: 0 }];
        config.providers = [{ CategoryMappings: [] }, { CategoryMappings: [] }];
        config.activeProviderIndex = 1;

        const restore = withDocument({}, {
            '#categoryMappingList .cm-row': [rowElement('Series', 7, { VodProviderId: NETFLIX, Country: 'DE' })],
        });
        try {
            config.syncCategoryMappingsFromUI();
        } finally {
            restore();
        }

        assert.deepStrictEqual(config.providers[0].CategoryMappings, []);
        assert.strictEqual(config.providers[1].CategoryMappings.length, 1);
        assert.strictEqual(config.providers[1].CategoryMappings[0].CategoryId, 7);
        assert.strictEqual(config.providers[1].CategoryMappings[0].ContentType, 'Series');
        assert.strictEqual(config.providers[1].CategoryMappings[0].VodProviderId, NETFLIX);
    });

    await t.test('leaves the stored mappings alone while no rows are drawn', () => {
        const config = loadConfig();
        const stored = [{ ContentType: 'Movie', CategoryId: 1, VodProviderId: NETFLIX, Country: '', Language: '', Tags: '', Notes: '' }];
        config.vodProviders = [{ Id: NETFLIX, Name: 'Netflix', IconVersion: 0 }];
        config.providers = [{ CategoryMappings: stored }];
        config.activeProviderIndex = 0;

        const restore = withDocument({});
        try {
            config.syncCategoryMappingsFromUI();
        } finally {
            restore();
        }

        assert.strictEqual(config.providers[0].CategoryMappings, stored);
    });

    await t.test('a provider from an older config without CategoryMappings is handled', () => {
        const config = loadConfig();
        config.vodProviders = [{ Id: NETFLIX, Name: 'Netflix', IconVersion: 0 }];
        config.providers = [{}];
        config.activeProviderIndex = 0;

        const restore = withDocument({}, {
            '#categoryMappingList .cm-row': [rowElement('Movie', 2, { VodProviderId: NETFLIX })],
        });
        try {
            config.syncCategoryMappingsFromUI();
        } finally {
            restore();
        }

        assert.strictEqual(config.providers[0].CategoryMappings.length, 1);
    });
});

test('readVodProviders reads the cards on the page, trimmed, and an empty list stays empty', () => {
    const config = loadConfig();
    config.vodProviders = [{ Id: JOYN, Name: 'stale', IconVersion: 5 }];

    const card = element({
        getAttribute: (attr) => ({ 'data-vp-id': NETFLIX, 'data-icon-version': '1700000000000' })[attr] || null,
        querySelector: (selector) => (selector === '.vp-name' ? element({ value: '  Netflix ' }) : null),
    });

    let restore = withDocument({ vodProviderList: element({ querySelectorAll: () => [card] }) });
    try {
        assert.deepStrictEqual(config.readVodProviders(), [{ Id: NETFLIX, Name: 'Netflix', IconVersion: 1700000000000 }]);
    } finally {
        restore();
    }

    // The page is the truth once it is drawn: removing the last entry must not bring back the stale one.
    restore = withDocument({ vodProviderList: element({ querySelectorAll: () => [] }) });
    try {
        assert.deepStrictEqual(config.readVodProviders(), []);
    } finally {
        restore();
    }
});

test('the icon upload and delete calls carry the MediaBrowser token and no X-Emby-Token', () => {
    const source = fs.readFileSync(CONFIG_PATH, 'utf8');
    const start = source.indexOf('uploadVodProviderIcon: function');
    const end = source.indexOf('renderVodProviderOptions: function');
    const upload = source.slice(start, end);

    assert.ok(upload.includes("'Authorization': 'MediaBrowser Token=' + ApiClient.accessToken()"), 'upload must send the token');
    assert.ok(source.includes('vodProviderAuthHeader: function'), 'delete uses the shared header');
    assert.ok(source.includes("'Authorization': 'MediaBrowser Token=' + ApiClient.accessToken() };"), 'shared header carries the token');
});
