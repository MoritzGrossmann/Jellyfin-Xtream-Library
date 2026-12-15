// Copyright (C) 2026  Roland Breitschaft
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

// With no provider set up, Save did nothing and said nothing: base URL, username and password were
// `required`, the browser refused the submit, and from any tab but Provider it could not even show
// why. Saving without a provider is allowed now (the other tabs, such as Category Mapping, have
// settings of their own), but a provider with only some of the three is still a mistake.

'use strict';

const test = require('node:test');
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');
const { loadConfig } = require('./helpers/config-harness');

const HTML = fs.readFileSync(path.join(
    __dirname, '..', '..', 'Jellyfin.Xtream.Library', 'Configuration', 'Web', 'config.html'), 'utf8');

test('the connection fields are not required by the browser', () => {
    for (const id of ['txtBaseUrl', 'txtUsername', 'txtPassword']) {
        const tag = HTML.match(new RegExp('<input[^>]*id="' + id + '"[^>]*>'));
        assert.ok(tag, id + ' is on the page');
        assert.ok(!/\brequired\b/.test(tag[0]), id + ' must not be required: it blocks saving without a provider');
    }
});

test('findIncompleteProvider', async (t) => {
    const config = loadConfig();
    const set = (...providers) => { config.providers = providers; return config.findIncompleteProvider(); };

    await t.test('no provider, or an empty one, is fine', () => {
        assert.strictEqual(set(), -1);
        assert.strictEqual(set({ BaseUrl: '', Username: '', Password: '' }), -1);
        assert.strictEqual(set({}), -1);
    });

    await t.test('a complete provider is fine', () => {
        assert.strictEqual(set({ BaseUrl: 'http://x', Username: 'u', Password: 'p' }), -1);
    });

    await t.test('a partly filled provider is found, whichever field is missing', () => {
        assert.strictEqual(set({ BaseUrl: 'http://x', Username: '', Password: '' }), 0);
        assert.strictEqual(set({ BaseUrl: '', Username: 'u', Password: 'p' }), 0);
        assert.strictEqual(set({ BaseUrl: 'http://x', Username: 'u', Password: '' }), 0);
    });

    await t.test('whitespace does not count as filled in', () => {
        assert.strictEqual(set({ BaseUrl: 'http://x', Username: '  ', Password: 'p' }), 0);
        assert.strictEqual(set({ BaseUrl: '  ', Username: ' ', Password: ' ' }), -1);
    });

    await t.test('the first offender is reported, past good and empty ones', () => {
        assert.strictEqual(set(
            { BaseUrl: 'http://x', Username: 'u', Password: 'p' },
            { BaseUrl: '', Username: '', Password: '' },
            { BaseUrl: 'http://y', Username: '', Password: '' },
            { BaseUrl: 'http://z', Username: '', Password: '' }), 2);
    });
});
