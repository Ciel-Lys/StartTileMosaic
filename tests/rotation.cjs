// Execute the exact script embedded in the tile package with an isolated Windows notification API.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const source = fs.readFileSync(path.join(__dirname, '../src/TileRuntime.cs'), 'utf8');
const script = source.match(/const string TilesJs\s*=\s*@"((?:""|[^"])*)";/)[1].replace(/""/g, '"');
const anchor = Date.UTC(2026, 0, 1);
let now = anchor + 1000;
let blocked = 2;
const settings = {};
const tiles = Array.from({ length: 4 }, (_, i) => ({
    queue: [], added: 0,
    enableNotificationQueue() {},
    update(notification) { this.current = notification.xml; },
    getScheduledTileNotifications() {
        return i % 2 ? { size: this.queue.length, getAt: n => this.queue[n] } : this.queue;
    },
    addToSchedule(notification) {
        if (blocked === i + 1 && this.queue.length === 6) throw Error('simulated failure');
        assert.ok(notification.id.length <= 16);
        this.queue.push(notification);
        this.added++;
    }
}));
function Notification(doc, date) { this.xml = doc.xml; this.date = date; }
class XmlDocument { loadXml(xml) { this.xml = xml; } }
const env = {
    Date: class extends Date { static now() { return now; } },
    tileConfig: { anchor, minutes: 5, order: [0, 2, 1], baseFirst: true, frames: 3,
        count: 4, wideTiles: [false, true, true, false] },
    Windows: {
        Storage: { ApplicationData: { current: { localSettings: { values: settings } } } },
        Data: { Xml: { Dom: { XmlDocument } } },
        UI: {
            StartScreen: { SecondaryTile: { exists: () => true } },
            Notifications: {
                TileNotification: Notification, ScheduledTileNotification: Notification,
                TileUpdateManager: { createTileUpdaterForSecondaryTile: key => tiles[Number(key.slice(-3))-1] }
            }
        }
    }
};
vm.runInNewContext(script, env);
assert.throws(env.refreshTiles, /simulated failure/);
assert.match(settings.rotationError, /2 .*simulated/);
assert.deepEqual(tiles.map(t => t.added), [96, 6, 96, 96]);
assert.ok(tiles[0].current.includes('Assets/Tile001-310.png'));
assert.ok(!tiles[0].current.includes('Wide.png'));
assert.ok(tiles[1].current.includes('Tile002-Wide.png'));
blocked = 0;
env.refreshTiles();
assert.equal(settings.rotationError, '');
env.refreshTiles();
for (const tile of tiles) {
    assert.equal(tile.added, 96);
    assert.equal(new Set(tile.queue.map(n => n.id)).size, 96);
    assert.match(tile.queue[0].xml, /F002-Tile/);
    assert.equal(+tile.queue[0].date, anchor + 300000);
    tile.queue.shift();
}
now += 300000;
env.refreshTiles();
for (const tile of tiles) {
    assert.equal(tile.added, 97);
    assert.equal(tile.queue.length, 96);
    assert.match(tile.current, /F002-Tile/);
}
console.log('PASS rotation: common frame, isolated failure, retry, no duplicate schedules, incremental refill');
