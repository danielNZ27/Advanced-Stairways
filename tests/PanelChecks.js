const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const dir = path.join(__dirname, "../Automatic Stairs/Icons/Finishes");
const catalog = require(path.join(dir, "catalog.json"));
const script = fs.readFileSync(process.argv[2] || path.join(__dirname, "../Automatic Stairs/UI/StairPanel.js"), "utf8");
function element(tagName) {
    return {
        tagName, style: {}, children: [], value: "", addEventListener() {},
        get firstChild() { return this.children[0]; },
        get lastChild() { return this.children.at(-1); },
        appendChild(child) { child.parentNode = this; this.children.push(child); },
        removeChild(child) {
            const i = this.children.indexOf(child);
            assert.notEqual(i, -1);
            this.children.splice(i, 1);
            child.parentNode = null;
        }
    };
}
const clicks = [];
const body = element("body");
const context = {
    window: {},
    document: {
        body, createElement: element,
        getElementById: id => body.children.find(el => el.id === id)
    },
    engine: { trigger: (...args) => clicks.push(args) }
};
function open(style, editing = false, finishes = 0, clipboard = 0, flat = false, autoLevel = true, connectedResult = -1, decor = 0, count = 0, parts = 31) {
    vm.runInNewContext(script.replace("__CATALOG__", JSON.stringify(catalog)).replace("__FINISHES__", finishes)
        .replace("__STYLE__", style).replace("__DECOR__", decor).replace("__CLIP_RESULT__", clipboard).replace("__CONNECTED_RESULT__", connectedResult)
        .replace("__CONNECTED_COUNT__", count).replace("__RANDOM_PARTS__", parts)
        .replace("__EDITING__", editing).replace("__FLAT__", flat).replace("__AUTO_LEVEL__", autoLevel)
        .replace("__CAN_FURNISH__", autoLevel).replace("__SESSION__", 31), context);
}
const panel = () => body.firstChild;
const content = () => panel().lastChild;
const all = (root = panel()) => [root, ...root.children.flatMap(all)];
const withText = (name, root) => all(root).filter(el => el.textContent === name);
function find(name, root) {
    const nodes = withText(name, root);
    assert.equal(nodes.length, 1, name);
    return nodes[0];
}
function click(name, root) {
    let button = find(name, root);
    while (button && !button.onclick) button = button.parentNode;
    assert(button, name);
    button.onclick();
    return button;
}
function event(group, option) {
    assert.deepEqual(clicks.at(-1), ["AutomaticStairs.Select", 31, group, option]);
}
const back = () => click("‹ Back");
function search(value) {
    const input = all().find(el => el.tagName === "input");
    input.value = value;
    input.oninput();
}
function checkImage(root, image) {
    const file = image + ".png";
    assert.equal(all(root).find(el => el.src).src, "coui://automaticstairs/Finishes/" + file);
    assert(fs.existsSync(path.join(dir, file)), file);
}

open(0);
open(0);
assert.equal(body.children.length, 1);
assert.match(panel().style.cssText,/left:var\(--screenPadding\)/);
assert.match(panel().firstChild.style.cssText,/var\(--panelColorDark\)/);
assert.equal(withText("Select all connected paths").length, 0);
assert.equal(withText("Apply current design to all connected paths").length, 0);
click("Stairs and Overpasses");
assert.equal(content().style.display, "none");
click("+", panel().firstChild);
assert.equal(content().style.display, "flex");
assert.equal(withText("Done").length, 0);
assert.equal(withText("Overpass").length, 0);

function checkTools() {
    ["Copy design", "Paste design"].forEach((name, i) => {
        click(name);
        event([13,14][i], 0);
    });
    const before = clicks.length;
    click("Randomize");
    assert.equal(withText("✓").length,5);
    click("Clear all");
    click("Randomize selected");
    assert.equal(clicks.length,before);
    click("Surface");
    click("Lighting");
    click("Randomize selected");
    event(12,17);
    click("Select all");
    click("Randomize selected");
    event(12,31);
    back();
    for (const [name, group, icon, labels] of [
        ["Furniture", 15, "d", ["None", "Benches", "Planters", "Promenade"]],
        ["Lighting", 16, "l", ["Off", "Modern", "Lantern", "Bollards"]]
    ]) {
        click(name);
        labels.forEach((label, i) => {
            checkImage(click(label), icon + i);
            event(group, i);
        });
        back();
        find(labels.at(-1));
    }
}
checkTools();
for (const [name, group, icon, labels] of [
    ["Handrails", 0, "r", ["Twin", "Picket", "Cable", "None", "Cross", "Slats", "Rustic", "Parapet"]],
    ["Supports", 2, "s", ["Pier", "Steel", "None", "Round", "Y-frame", "Trestle"]]
]) {
    click(name);
    labels.forEach((label, i) => {
        checkImage(click(label), icon + i);
        event(group, i);
        assert.equal(withText("Finish").length, label === "None" ? 0 : 1);
    });
    back();
    checkImage(find(name).parentNode, icon + (labels.length - 1));
}
for (const [name, group] of [["Surface",9], ["Handrails",10], ["Supports",11]]) {
    click(name);
    if (group !== 9) click("Finish");
    for (const family of new Set(catalog.map(entry => entry[0]))) {
        click(family);
        catalog.forEach(([material, label], i) => {
            if (material !== family) return;
            checkImage(click(label, content()), i);
            event(group, i + 1);
        });
        click("All materials");
    }
    if (group !== 9) {
        click("Automatic");
        event(group, 0);
        back();
        checkImage(find("Finish").parentNode, "auto");
    } else {
        assert.equal(withText("Automatic").length, 0);
        click("Selected");
        find("Rubber");
        click("All materials");
    }
    back();
}
const hashes = catalog.map((_, i) => require("crypto").createHash("sha256").update(fs.readFileSync(path.join(dir, i + ".png"))).digest("hex"));
assert.equal(new Set(hashes).size, 160);

click("Surface");
search("wood");
find("24 finishes");
click("›");
find("2 / 3");
click("White oak");
event(9, 95);
find("2 / 3");
click("‹");
find("1 / 3");
click("‹");
find("3 / 3");
search("  OAK   white ");
find("1 finish");
click("White oak");
event(9, 95);
search("no-match");
find("0 finishes");
click("Clear");
find("Browse by material");
back();
find("Timber · White oak");

body.children.length = 0;
open(2 + (2 << 2) + (1 << 4));
["Cable", "Timber", "Steel", "3.0 m"].forEach(name => find(name));
for (let i = 0; i < 16; i++) click("+", content());
find("8.0 m");
event(4,12);
for (let i = 0; i < 16; i++) click("−", content());
find("2.0 m");
event(4,0);
click("Supports");
find("Ends only");
for (let i = 1; i <= 19; i++) {
    click("+", content());
    find((2 + 2 * i) + " m");
    event(5,i);
}
click("+", content());
find("40 m");
for (let i = 0; i < 20; i++) click("−", content());
find("Ends only");

body.children.length = 0;
open(3 | (3 << 2) | (1 << 4) | (7 << 6) | (14 << 9) | (4 << 13), true, (160 << 8) | (82 << 16) | (2 << 24) | (1 << 26), 3);
["Edit Overpass/Path", "Parapet", "Checker plate", "Trestle", "8.0 m", "Planters", "Modern", "No stair design on clipboard"].forEach(name => find(name));
assert.equal(find("Apply current design to all connected paths").textContent, "Apply current design to all connected paths");
click("Apply current design to all connected paths");
event(18, 0);
click("Select all connected paths");
event(18, 1);
assert.equal(find("Furniture").parentNode.style.display, "flex");
checkTools();
assert.equal(find("Auto").style.fontWeight, "700");
const stairs = find("Stairs").parentNode;
const overpass = find("Overpass/Path").parentNode;
stairs.onmousedown({button:0});
event(17,1);
find("Auto").parentNode.onmouseenter({buttons:1});
event(17,0);
overpass.onmouseenter({buttons:1});
event(17,2);
overpass.parentNode.onmouseup();
const released = clicks.length;
stairs.onmouseenter({buttons:0});
overpass.onclick();
assert.equal(clicks.length, released);
click("Handrails");
find("Rubber · Plum");
back();
assert.equal(find("Overpass/Path").style.fontWeight,"700");
click("Auto");
event(17,0);
click("Supports");
find("Planks · Maple");
find("10 m");
click("−", content());
event(5,3);
click("None");
assert.equal(withText("Support spacing").length, 0);
click("Pier");
find("8 m");
back();
["Left", "Both", "Right"].forEach((name, i) => {
    click(name);
    event(6, [1,0,2][i]);
});
assert.equal(withText("Fix paths").length, 0);
context.window.asPositionGrips(10,20,30,40);
assert.equal(body.children[1].style.left, "10%");
for (let side = 1; side <= 2; side++) {
    body.children[side].onmousedown({button:0,stopPropagation(){}});
    event(7,side);
}
context.window.asRemoveGrips();
assert.equal(body.children.length, 1);
["Revert", "Done"].forEach((name, option) => {
    click(name);
    event(3,option);
});
body.children.length=0;
open(1 << 27,true, 3 << 24);
assert.equal(find("Edit Stairs").textContent, "Edit Stairs");
assert.equal(find("Furniture").parentNode.style.display, "none");
assert.equal(find("Stairs").style.fontWeight,"700");
body.children.length=0;
open(2 << 27,true,0,0,true);
assert.equal(find("Edit Overpass/Path").textContent, "Edit Overpass/Path");
assert.equal(find("Furniture").parentNode.style.display, "flex");
assert.equal(find("Overpass/Path").style.fontWeight,"700");
find("Stairs need a height difference.");
const flatClicks=clicks.length;
click("Stairs");
assert.equal(clicks.length,flatClicks);
click("Auto");
event(17,0);
body.children.length=0;
open(0,true,3 << 24,0,false,false);
assert.equal(find("Edit Stairs").textContent,"Edit Stairs");
assert.equal(find("Furniture").parentNode.style.display,"none");
click("Overpass/Path");
event(17,2);
assert.equal(find("Edit Overpass/Path").textContent,"Edit Overpass/Path");
assert.equal(find("Furniture").parentNode.style.display,"flex");
click("Auto");
event(17,0);
assert.equal(find("Edit Stairs").textContent,"Edit Stairs");
assert.equal(find("Furniture").parentNode.style.display,"none");
body.children.length = 0;
open(0, true, 0, 0, false, true, 4);
find("Design applied to 4 connected Paths Enhanced sections");
body.children.length = 0;
open(0, true, 0, 0, false, true, 1);
find("Design applied to 1 connected Paths Enhanced section");
body.children.length = 0;
open(0, true, 0, 0, false, true, 0);
find("No connected Paths Enhanced sections needed changes");
body.children.length = 0;
open(0, true);
click("Furniture");
assert.equal(withText("Furniture density").length, 0);
click("Promenade");
click("Widen to 4 m");
event(4,4);
for (const [i, name] of ["Sides","Alternate","Middle","All three"].entries()) {
    click(name);
    event(19,i);
}
click("Widen to 6.5 m");
event(4,9);
for (const [i, name] of ["Standard","Sparse","Busy","Packed"].entries()) {
    click(name);
    event(20,i);
}
find("About 2.8 m between rows.");
click("Finish");
search("white oak");
click("White oak");
event(24,95);
back();
find("Timber · White oak");
back();
find("6.5 m");
click("Lighting");
click("Lantern");
click("Both sides");
event(22,1);
click("Packed");
event(21,3);
click("Cool");
event(23,1);
click("Off");
assert.equal(withText("Light colour").length,0);
body.children.length = 0;
open(14 << 9,true, (3 << 24) | (2 << 26),0,false,true,-1, 3 | (3<<2) | (2<<4) | 64 | (1<<8) | (95<<10));
click("Furniture");
find("Timber · White oak");
assert.equal(find("All three").style.backgroundColor,find("Packed").style.backgroundColor);
assert.notEqual(find("Sides").style.backgroundColor,find("Packed").style.backgroundColor);
back();
click("Lighting");
for (const option of ["Busy","Both sides","Cool"])
    assert.notEqual(find(option).style.backgroundColor,find("Standard").style.backgroundColor);
console.log("Pass: furniture finish, widening shortcuts, row layouts, densities and light colours");
body.children.length = 0;
open(14 << 9, true);
click("Furniture");
click("Benches");
click("All three");
find("Side rows");
const middleBar = () => find("Middle row").parentNode.parentNode;
click("Planters",middleBar());
event(27,2);
assert.equal(withText("Back to back").length,0);
click("Mix",middleBar());
event(27,3);
click("Back to back");
event(28,1);
click("Loose");
event(25,2);
click("Shuffle");
event(29,1);
click("Even");
assert.equal(withText("Shuffle").length,0);
click("Sides");
assert.equal(withText("Middle row").length,0);
back();
click("Lighting");
click("Bollards");
click("Natural");
event(26,1);
click("Shuffle");
event(30,1);

body.children.length = 0;
open(0,true,0,0,false,false,-1,0,6,6);
find("6 sections selected");
find("Edit connected paths");
assert.equal(find("Furniture").parentNode.style.display,"flex");
assert.equal(body.children.length,1);
click("Edit this section only");
event(18,1);
click("Randomize");
assert.equal(withText("✓").length,2);
click("Randomize selected");
event(12,6);
click("×");
event(3,1);
body.children.length = 0;
open(0,true,0,0,false,true,-1,0,1);
find("No other connected Paths Enhanced sections.");
console.log("Pass: left panel theme, connected selection toggle, close and randomize checklist");
for (const editing of [true,false]) {
    body.children.length=0;
    open(0, editing);
    click("Randomize");
    click("Clear all");
    click("Surface");
    const roll = click("Randomize selected");
    event(12,1);
    panel().showRoll(31,0,95,0);
    find("Timber · White oak");
    assert.equal(withText("✓").length,1);
    assert.equal(click("Randomize selected"),roll);
    event(12,1);
    panel().showRoll(31,0,1,0);
    assert.equal(withText("Timber · White oak").length,0);
    assert.equal(find("Randomize selected"),roll);
    panel().showRoll(30,0,95,0);
    assert.equal(withText("Timber · White oak").length,0);
    back();
    checkImage(find("Surface").parentNode,0);
    click("Randomize");
    assert.equal(withText("✓").length,1);
    click("Randomize selected");
    back();
    panel().showRoll(31,0,95,0);
    checkImage(find("Surface").parentNode,94);
}
console.log("Pass: repeated rolls keep the same button, ticks and previews in build and edit modes");
console.log("Pass: middle overrides, back-to-back benches and independent spacing shuffles");
console.log("Pass: build and edit, connected design action, no Fix paths button, mode slider, furniture visibility, all designs, 160 finishes on all parts, search, paging, sizing, grips, clipboard and actions");
