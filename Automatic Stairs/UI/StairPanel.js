(function (style, editing, session, finishes, catalog, connectedResult, connectedCount, randomParts) {
    var id = "automatic-stair-options";
    if (!document.body) return;
    var existing = document.getElementById(id);
    if (existing) {
        if (existing.fitPanel) existing.fitPanel();
        return;
    }

    // Keep the same group numbers and one-based finish IDs as StairStyle.Select.
    function readStyle(style, finishes, decor) {
        function design(i) { return ((style >> (i * 2)) & 3) | (((style >> (6 + i)) & 1) << 2); }
        return {
            0: design(0), 2: design(2), 4: ((style >> 9) & 15) ^ 2,
            5: (style >> 13) & 31, 6: (style >> 18) & 3,
            9: (finishes & 255) || design(1) + 1, 10: (finishes >> 8) & 255,
            11: (finishes >> 16) & 255, 15: (finishes >> 24) & 3, 16: (finishes >> 26) & 3,
            17: (style >> 27) & 3, 19: decor & 3, 20: (decor >> 2) & 3,
            21: (decor >> 4) & 3, 22: (decor >> 6) & 1, 23: (decor >> 8) & 3, 24: (decor >> 10) & 255,
            25: (decor >> 18) & 3, 26: (decor >> 20) & 3, 27: (decor >> 22) & 3,
            28: (decor >> 24) & 1, 29: (decor >> 25) & 7, 30: (decor >> 28) & 7
        };
    }
    var selected = readStyle(style, finishes, __DECOR__);
    var designs = {
        0: { title: "Handrails", icon: "r", finish: 10, none: 3,
            names: ["Twin", "Picket", "Cable", "None", "Cross", "Slats", "Rustic", "Parapet"] },
        2: { title: "Supports", icon: "s", finish: 11, none: 2,
            names: ["Pier", "Steel", "None", "Round", "Y-frame", "Trestle"] },
        15: { title: "Furniture", icon: "d", finish: 24, none: 0, names: ["None", "Benches", "Planters", "Promenade"] },
        16: { title: "Lighting", icon: "l", none: 0, names: ["Off", "Modern", "Lantern", "Bollards"] }
    };
    function select(group, value) {
        selected[group] = value;
        engine.trigger("AutomaticStairs.Select", session, group, value);
    }
    function finishName(value) {
        if (!value) return "Automatic";
        var entry = catalog[value - 1];
        return entry[0] === "Classic" ? entry[1] : entry[0] + " · " + entry[1];
    }
    function finishIcon(value) { return value ? value - 1 : "auto"; }

    var line = "display:flex;flex-direction:row;align-items:center;";
    var column = "display:flex;flex-direction:column;";
    var grow = "flex-grow:1;flex-basis:0;";
    var center = line + "justify-content:center;";
    // Follow the game theme without depending on its generated class names.
    var muted = "color:var(--textColorDimmer);font-size:var(--fontSizeS);";
    var ink = "var(--sectionHeaderColor)", hover = "var(--hoverColorNormal)";
    var active = "var(--selectedColor)", accent = "var(--accentColorNormal)";
    var divider = "border-top:var(--stroke2) solid var(--dividerColor);";
    var dark = "background-color:var(--panelColorDark);backdrop-filter:var(--panelBlur);";
    function add(parent, tag, css, text) {
        var el = document.createElement(tag);
        el.style.cssText = css;
        if (text) el.textContent = text;
        parent.appendChild(el);
        return el;
    }
    function box(parent, css, text) { return add(parent, "div", css, text); }
    function clear(parent) {
        while (parent.firstChild) parent.removeChild(parent.firstChild);
    }
    function button(parent, css, label, click, color) {
        var el = box(parent, "cursor:pointer;border-radius:var(--panelRadiusInnerSIP);coh-font-fit-mode:shrink;" + css, label);
        var base = color || ink;
        el.style.backgroundColor = base;
        el.onmouseenter = function () { el.style.backgroundColor = base === active ? "var(--selectedColor-hover)" : hover; };
        el.onmouseleave = function () { el.style.backgroundColor = base; };
        el.onclick = click;
        return el;
    }
    function picture(parent, icon, width, height) {
        var img = add(parent, "img", "border-radius:5rem;width:" + width + "rem;height:" + height + "rem;");
        img.src = "coui://automaticstairs/Finishes/" + icon + ".png";
    }
    function hint(parent, text) { return box(parent, muted + "text-align:center;margin:9rem 4rem 0;", text); }
    function pair(parent, index) {
        return index % 2 ? parent.lastChild : box(parent, line + "margin-top:6rem;");
    }
    function half(index) { return grow + (index % 2 ? "margin-left:6rem;" : ""); }

    // Same origin and font-scaled width as Selected Info. Leave room below
    // for the asset palette and elevation controls while drawing a path.
    var panel = box(document.body, column + "position:absolute;left:var(--screenPadding);" +
        "top:calc(var(--screenPadding) * 2 + var(--floatingToggleSize));" +
        "width:calc(400rem * (0.33333 + var(--fontScale) / 1.5));min-width:370rem;max-width:580rem;" +
        "max-height:calc(100vh - var(--screenPadding) * 2 - var(--floatingToggleSize) - " + (editing ? "128rem" : "420rem") + ");" +
        "z-index:45;pointer-events:auto;color:var(--normalTextColor);border-radius:var(--panelRadius);" +
        "font-size:var(--fontSizeS);overflow:hidden;");
    panel.id = id;
    var header = box(panel, line + dark + "flex-shrink:0;padding:6rem 10rem;min-height:46rem;color:" + accent + ";");
    var heading = box(header, line + grow);
    var toggle = button(header, center + "width:32rem;height:32rem;font-size:25rem;color:white;",
        editing ? "×" : "−", editing ? function () { select(3, 1); } : collapse, "transparent");
    var body = box(panel, column + "min-height:0;flex-shrink:1;");
    var multi = editing && connectedCount > 1;
    if (multi) box(body, center + "height:30rem;flex-shrink:0;background-color:" + active + ";font-weight:700;",
        connectedCount + " sections selected");
    var viewport = box(body, column + "min-height:0;flex-shrink:1;overflow:hidden;position:relative;" +
        "background-color:var(--panelColorNormal);backdrop-filter:var(--panelBlur);");
    var content = box(viewport, column + "flex-shrink:0;padding:4rem 10rem 10rem;");
    var scrollBar = box(viewport, "position:absolute;display:none;right:0;top:4rem;bottom:4rem;width:12rem;cursor:pointer;");
    var thumb = box(scrollBar, "position:absolute;right:3rem;width:5rem;background-color:var(--accentColorLight);border-radius:3rem;");
    var footer = box(body, column + dark + "flex-shrink:0;");
    var open = true, pageTitle, furnitureRow;
    var scroll = 0, grab = null;
    function fitPanel() {
        if (!open || !viewport.getBoundingClientRect) return;
        var height = viewport.getBoundingClientRect().height;
        var full = content.getBoundingClientRect().height;
        if (height < 1 || full < 1) return;
        var max = Math.max(0, full - height);
        scroll = Math.min(max, Math.max(0, scroll));
        content.style.transform = "translateY(" + (-scroll) + "px)";
        scrollBar.style.display = max > 1 ? "flex" : "none";
        thumb.style.height = (100 * height / full) + "%";
        thumb.style.top = (100 * scroll / full) + "%";
    }
    panel.fitPanel = fitPanel;
    function layout() {
        if (window.requestAnimationFrame) window.requestAnimationFrame(fitPanel);
    }
    function moveThumb(e) {
        var track = scrollBar.getBoundingClientRect();
        if (!track.height) return;
        scroll = (e.clientY - track.top - grab) * content.getBoundingClientRect().height / track.height;
        fitPanel();
    }
    scrollBar.onmousedown = function (e) {
        if (e.button !== 0) return;
        var rect = thumb.getBoundingClientRect();
        grab = e.target === thumb ? e.clientY - rect.top : rect.height * 0.5;
        moveThumb(e);
    };
    panel.onmousemove = function (e) {
        if (grab !== null) moveThumb(e);
    };
    panel.onmouseup = panel.onmouseleave = function () { grab = null; };
    panel.addEventListener("wheel", function (e) {
        if (!e.deltaY || !open) return;
        scroll += e.deltaY > 0 ? 84 : -84;
        fitPanel();
        e.preventDefault();
    });
    panel.addEventListener("click", layout);
    function collapse() {
        open = !open;
        toggle.textContent = open ? "−" : "+";
        body.style.display = open ? "flex" : "none";
        layout();
    }
    function page(title, back) {
        panel.showRoll = null;
        clear(heading);
        clear(content);
        clear(footer);
        scroll = 0;
        content.style.transform = "translateY(0px)";
        layout();
        var titleBar = box(heading, line + grow);
        if (back) {
            button(titleBar, center + "width:60rem;height:32rem;color:white;", "‹ Back", back, "transparent");
        } else {
            add(titleBar, "img", "width:32rem;height:32rem;").src = "coui://automaticstairs/PathsEnhanced.png";
            if (!editing) {
                titleBar.onclick = collapse;
                titleBar.style.cursor = "pointer";
            }
        }
        pageTitle = box(titleBar, grow + "text-align:center;coh-font-fit-mode:shrink;font-size:var(--fontSizeL);font-weight:700;" +
            (back ? "margin-right:28rem;" : ""), title);
    }
    function section(title) {
        box(content, divider + "margin:6rem -10rem 0;padding:8rem 15rem 3rem;color:var(--accentColorLight);" +
            "font-size:var(--fontSizeXS);font-weight:700;text-transform:uppercase;", title);
    }
    function row(parent, label, value, icon, click, inactive) {
        var el = button(parent, line + "height:40rem;padding:0 6rem;", "", click, "transparent");
        var preview = box(el, center + "width:40rem;margin-right:8rem;");
        var wide = typeof icon === "string";
        picture(preview, icon, wide ? 40 : 28, wide ? 24 : 28);
        if (inactive) preview.style.opacity = "0.55";
        box(el, "color:var(--textColorDim);", label);
        box(el, grow + muted + "opacity:0.84;text-align:right;coh-font-fit-mode:shrink;margin-left:6rem;", value);
        box(el, "font-size:20rem;color:" + accent + ";margin-left:9rem;", "›");
        return el;
    }
    function stepper(parent, group, title, maximum, format) {
        var bar = box(parent, line + "margin:5rem 6rem 0;");
        box(bar, grow, title);
        var control = center + "width:42rem;height:34rem;font-size:21rem;";
        var minus = button(bar, control, "−", function () { change(-1); });
        var value = box(bar, center + "width:94rem;font-weight:700;");
        var plus = button(bar, control, "+", function () { change(1); });
        function change(delta) {
            var next = selected[group] + delta;
            if (next < 0 || next > maximum) return;
            if (delta) select(group, next);
            value.textContent = format(next);
            minus.style.opacity = next === 0 ? "0.35" : "1";
            plus.style.opacity = next === maximum ? "0.35" : "1";
        }
        change(0);
    }
    var autoLevel = __AUTO_LEVEL__;
    function isOverpass() {
        return selected[17] === 2 || (selected[17] === 0 && autoLevel);
    }
    function updateModePresentation() {
        if (editing && pageTitle) pageTitle.textContent = multi ? "Edit connected paths" :
            "Edit " + (isOverpass() ? "Overpass/Path" : "Stairs");
        if (furnitureRow) furnitureRow.style.display = multi || isOverpass() ? "flex" : "none";
    }
    function modeSlider() {
        // The centre stop is Auto (zero in saved styles). Each label and its
        // part of the track share a hit area so dragging also works at UI scale.
        var flat = __FLAT__;
        var slider = box(content, line + "position:relative;height:54rem;margin:2rem 0 4rem;user-select:none;");
        box(slider, "position:absolute;left:16.67%;right:16.67%;top:13rem;height:4rem;background-color:var(--activeColorNormal);border-radius:2rem;");
        var dragging = false, stops = [];
        function update() {
            stops.forEach(function (stop) {
                var on = selected[17] === stop.mode;
                stop.dot.style.backgroundColor = on ? accent : "var(--accentColorLight)";
                stop.dot.style.width = stop.dot.style.height = on ? "16rem" : "9rem";
                stop.label.style.color = on ? accent : "var(--textColorDimmer)";
                stop.label.style.fontWeight = on ? "700" : "500";
            });
            updateModePresentation();
        }
        [1, 0, 2].forEach(function (mode) {
            var disabled = flat && mode === 1;
            var target = box(slider, column + grow + "position:relative;align-items:center;height:54rem;cursor:" +
                (disabled ? "default;opacity:0.45;" : "pointer;"));
            var track = box(target, center + "height:30rem;width:100%;");
            var dot = box(track, "border-radius:8rem;");
            var label = box(target, "font-size:var(--fontSizeS);", ["Auto", "Stairs", "Overpass/Path"][mode]);
            stops.push({ mode: mode, dot: dot, label: label });
            function choose() {
                if (disabled || (mode === selected[17] && !multi)) return;
                select(17, mode);
                update();
            }
            target.onclick = choose;
            target.onmousedown = function (e) {
                if (e.button !== 0 || disabled) return;
                dragging = true;
                choose();
            };
            target.onmouseenter = function (e) {
                if (dragging && e.buttons !== 0) choose();
            };
        });
        slider.onmouseup = slider.onmouseleave = function () { dragging = false; };
        update();
        if (flat) box(content, muted + "text-align:center;margin-bottom:4rem;", "Stairs need a height difference.");
    }
    function overview() {
        page(editing ? "Edit Stairs" : "Stairs and Overpasses");
        // Back can be clicked before the game thread returns the latest roll.
        panel.showRoll = function (source, values, maps, decorations) {
            if (source !== session) return;
            selected = readStyle(values, maps, decorations);
            overview();
        };
        furnitureRow = null;
        if (editing) modeSlider();
        section("Appearance");
        row(content, "Surface", finishName(selected[9]), finishIcon(selected[9]), function () {
            materials(9, overview);
        });
        [0, 2, 15, 16].forEach(function (group) {
            var item = designs[group], value = selected[group];
            var inactive = value === item.none;
            var icon = item.icon + (inactive ? 1 : value);
            var itemRow = row(content, item.title, item.names[value], icon, function () { gallery(group); }, inactive);
            if (group === 15) furnitureRow = itemRow;
        });
        updateModePresentation();
        section("Dimensions");
        stepper(content, 4, "Walkway width", 12, function (i) { return (2 + i * 0.5).toFixed(1) + " m"; });
        var sides = box(content, line + "margin:5rem 6rem 0;");
        box(sides, grow, "Widen");
        var directions = box(sides, line + "width:178rem;");
        function showDirections() {
            clear(directions);
            [1, 0, 2].forEach(function (side, j) {
                button(directions, center + grow + "height:32rem;font-size:14rem;" + (j ? "margin-left:4rem;" : ""),
                    ["Both", "Left", "Right"][side], function () {
                        select(6, side);
                        showDirections();
                    }, selected[6] === side ? active : ink);
            });
        }
        showDirections();
        var tip = multi ? "Only the settings you change apply to every section." :
            connectedCount === 1 ? "No other connected Paths Enhanced sections." :
            editing ? "Drag L or R to move one edge." : "Use the normal cursor to edit a placed section.";
        var note = hint(content, tip);
        var tools = box(footer, line + "padding:8rem 10rem;");
        ["Copy design", "Paste design", "Randomize"].forEach(function (label, i) {
            button(tools, center + grow + "height:34rem;font-size:14rem;" + (i ? "margin-left:5rem;" : ""),
                label, function () {
                    if (i === 2) randomMenu();
                    else select(i === 0 ? 13 : 14, 0);
                });
        });
        if (clipboardResult) {
            note.textContent = ["", "Design copied", "Design pasted · Width and position kept", "No stair design on clipboard", "Clipboard unavailable"][clipboardResult];
            if (clipboardResult > 2) note.style.color = "#ffc583";
            if (window.setTimeout) window.setTimeout(function () {
                note.textContent = tip;
                note.style.color = "var(--textColorDimmer)";
            }, 3000);
            clipboardResult = 0;
        }
        if (editing) {
            button(footer, center + "height:34rem;margin:0 10rem 5rem;font-size:var(--fontSizeS);",
                multi ? "Edit this section only" : "Select all connected paths",
                function () { select(18, 1); }, multi ? active : ink);
            button(footer, center + "height:34rem;margin:0 10rem;font-size:var(--fontSizeS);", "Apply current design to all connected paths", function () {
                select(18, 0);
            });
            if (connectedResult >= 0) {
                note.textContent = connectedResult > 0
                    ? "Design applied to " + connectedResult + " connected Paths Enhanced section" + (connectedResult === 1 ? "" : "s")
                    : "No connected Paths Enhanced sections needed changes";
                if (window.setTimeout) window.setTimeout(function () {
                    note.textContent = tip;
                    note.style.color = "var(--textColorDimmer)";
                }, 3000);
            }
            var actions = box(footer, line + divider + "padding:8rem 10rem;margin-top:8rem;");
            ["Revert", "Done"].forEach(function (label, i) {
                button(actions, center + grow + "height:34rem;font-weight:700;" + (i ? "margin-left:6rem;" : ""), label,
                    function () { select(3, i); }, i ? active : ink);
            });
        }
    }

    function randomMenu() {
        page("Randomize", overview);
        var parts = randomParts;
        var options = [
            ["Surface", finishIcon(selected[9]), "Material"],
            ["Handrails", "r" + selected[0], "Style and finish"],
            ["Supports", "s" + selected[2], "Style, finish and spacing"],
            ["Furniture", "d" + selected[15], "Style, finish and layout"],
            ["Lighting", "l" + selected[16], "Lights, colour and spacing"]
        ];
        var bar = box(content, line + "padding:6rem 4rem;");
        box(bar, grow + "font-weight:700;", "Include");
        var toggleAll = button(bar, center + "width:100rem;height:30rem;", "", function () {
            parts = parts === 31 ? 0 : 31;
            update();
        });
        var previews = [], descriptions = [];
        var checks = options.map(function (item, i) {
            var entry = button(content, line + "height:52rem;padding:0 9rem;", "", function () {
                parts ^= 1 << i;
                update();
            }, "transparent");
            var preview = box(entry, center + "width:44rem;margin-right:10rem;");
            previews.push(preview);
            picture(preview, item[1], i ? 44 : 28, 28);
            var label = box(entry, column + grow);
            box(label, "font-weight:700;", item[0]);
            descriptions.push(box(label, "font-size:var(--fontSizeXS);opacity:0.82;", item[2]));
            return box(entry, center + "width:23rem;height:23rem;border-radius:4rem;border:2rem solid var(--accentColorLight);font-size:18rem;");
        });
        hint(content, "Width, position and stair mode stay the same.");
        var roll = button(footer, center + "height:36rem;margin:9rem 10rem;font-weight:700;", "Randomize selected", function () {
            if (!parts) return;
            randomParts = parts;
            select(12, parts);
        }, active);
        panel.showRoll = function (source, values, maps, decorations) {
            if (source !== session) return;
            selected = readStyle(values, maps, decorations);
            [9, 0, 2, 15, 16].forEach(function (group, i) {
                var item = designs[group], value = selected[group];
                clear(previews[i]);
                picture(previews[i], item ? item.icon + value : finishIcon(value), i ? 44 : 28, 28);
                descriptions[i].textContent = item ? item.names[value] : finishName(value);
            });
        };
        function update() {
            checks.forEach(function (check, i) {
                var checked = parts & (1 << i);
                check.textContent = checked ? "✓" : "";
                check.style.backgroundColor = checked ? active : ink;
            });
            toggleAll.textContent = parts === 31 ? "Clear all" : "Select all";
            roll.style.opacity = parts ? "1" : "0.4";
        }
        update();
    }

    function choices(parent, title, group, options, redraw) {
        var header = box(parent, line + "margin:10rem 2rem 0;");
        box(header, grow + "font-weight:700;", title);
        var bar = box(parent, line + "margin-top:6rem;");
        options.forEach(function (item, i) {
            var chosen = selected[group] === item[0];
            button(bar, center + grow + "height:33rem;font-size:14rem;" +
                (i ? "margin-left:4rem;" : "") + (chosen ? "color:white;font-weight:700;" : ""),
                item[1], function () { select(group, item[0]); redraw(); }, chosen ? active : ink);
        });
        return header;
    }
    function decorationOptions(parent, group, redraw) {
        var furniture = group === 15;
        if (furniture) {
            choices(parent, "Placement", 19, [[0,"Sides"], [1,"Alternate"], [2,"Middle"], [3,"All three"]], redraw);
            var middleKind = selected[19] === 3 && selected[27] ? selected[27] : selected[15];
            if (selected[19] === 3)
                choices(parent, "Middle row", 27, [[0,"Match"], [1,"Benches"], [2,"Planters"], [3,"Mix"]], redraw);
            if (selected[19] >= 2 && middleKind !== 2)
                choices(parent, "Middle benches", 28, [[0,"Single"], [1,"Back to back"]], redraw);
            if (selected[19] === 3 && selected[27] === 3) hint(parent, "The middle row alternates benches and planters.");
        } else {
            choices(parent, "Placement", 22, [[0,"Alternate sides"], [1,"Both sides"]], redraw);
        }
        var density = furniture ? 20 : 21;
        choices(parent, furniture ? "Furniture density" : "Light density", density,
            [[1,"Sparse"], [0,"Standard"], [2,"Busy"], [3,"Packed"]], redraw);
        var variation = furniture ? 25 : 26, seed = furniture ? 29 : 30;
        var header = choices(parent, "Spacing", variation, [[0,"Even"], [1,"Natural"], [2,"Loose"]], redraw);
        if (selected[variation]) {
            button(header, center + "width:86rem;height:26rem;font-size:14rem;color:" + accent + ";",
                "Shuffle", function () { select(seed, (selected[seed] + 1) % 8); redraw(); });
        }
        var spacing = furniture ? [8,14,4.5,2.8] : selected[16] === 3 ? [5,8,3.25,2] : [10,16,6.5,4];
        hint(parent, "About " + spacing[selected[density]] + (furniture ? " m between rows." : " m between light positions."));
        if (!furniture) {
            choices(parent, "Light colour", 23, [[0,"Default"], [1,"Cool"], [3,"Warm"], [2,"Amber"]], redraw);
            return;
        }
        var middle = selected[19] >= 2;
        var width = 2 + selected[4] * 0.5;
        if (multi) {
            hint(parent, "Furniture appears on suitable path sections from 4 m wide. Middle rows need 6.5 m.");
        } else if (!__CAN_FURNISH__) {
            hint(parent, "This slope is too steep for furniture.");
        } else if (width < 4 || (middle && width < 6.5)) {
            var target = middle ? 6.5 : 4;
            hint(parent, width < 4 ? "This path is too narrow for furniture." :
                "Using the sides until the path is 6.5 m wide.");
            button(parent, center + "height:36rem;margin-top:8rem;color:" + accent + ";",
                "Widen to " + target + " m", function () { select(4, (target - 2) * 2); redraw(); });
        } else {
            hint(parent, ["Both edges, with a clear walkway down the middle.",
                "One item per row, switching sides each time.",
                "A middle row with walking space on both sides.",
                "Both edges and the middle, with two clear walkways."][selected[19]]);
        }
    }
    function gallery(group) {
        var item = designs[group];
        page(item.title, overview);
        var furniture = group === 15;
        var caption = furniture && box(content, "margin:6rem 2rem 0;font-weight:700;");
        var grid = box(content, furniture ? line + "margin-top:6rem;" : column);
        var details = box(content, column);
        function draw() {
            clear(grid);
            clear(details);
            if (furniture) caption.textContent = selected[19] === 3 ? "Side rows" :
                selected[19] === 2 ? "Middle row" : "Furniture style";
            item.names.forEach(function (name, value) {
                var chosen = selected[group] === value;
                var size = furniture ? grow + (value ? "margin-left:4rem;" : "") : half(value);
                var tile = button(furniture ? grid : pair(grid, value), column + size +
                    "align-items:center;padding:6rem 0;border:2rem solid " + (chosen ? accent : ink) + ";", "",
                    function () { select(group, value); draw(); }, chosen ? active : ink);
                picture(tile, item.icon + value, furniture ? 70 : 100, furniture ? 42 : 60);
                box(tile, "margin-top:3rem;font-size:" + (furniture ? 13 : 15) + "rem;font-weight:700;", name);
            });
            if (item.finish && selected[group] !== item.none) {
                var current = selected[item.finish];
                row(details, "Finish", finishName(current), finishIcon(current), function () {
                    materials(item.finish, function () { gallery(group); });
                });
                if (group === 2) {
                    stepper(details, 5, "Support spacing", 19, function (i) { return i ? (2 + i * 2) + " m" : "Ends only"; });
                }
            }
            if ((group === 15 || group === 16) && selected[group] !== item.none)
                decorationOptions(details, group, draw);
        }
        draw();
        if (furniture) hint(content, "Allow 4 m of clear length. Promenade alternates benches and planters.");
        if (group === 16) hint(content, "Lights turn on at dusk on stairs and flat decks.");
    }

    // Group by the catalog's material names without changing the IDs stored in saves.
    var families = {};
    var keywords = { Planks: "wood", Timber: "wood", Bamboo: "wood", Brushed: "metal",
        Patina: "metal", "Tread plate": "metal", Granite: "stone", Marble: "stone", Sandstone: "stone" };
    catalog.forEach(function (entry, i) {
        var family = entry[0];
        if (!families[family]) families[family] = [];
        families[family].push(i + 1);
    });
    function materials(group, back) {
        page({ 9: "Surface", 10: "Handrail finish", 11: "Support finish", 24: "Furniture finish" }[group], back);
        var bar = box(content, line + "background-color:var(--sectionHeaderColor);border:1rem solid var(--dividerColor);border-radius:var(--panelRadiusInnerSIP);padding:4rem;margin-top:6rem;");
        var label = box(bar, "color:" + accent + ";font-size:15rem;margin:0 5rem;", "Search");
        var input = add(bar, "input", grow + "width:0;height:32rem;font-size:16rem;background-color:transparent;border:0;color:white;padding:0 8rem;");
        input.type = "text";
        input.placeholder = "All finishes";
        label.onclick = function () { input.focus(); };
        var reset = button(bar, center + "height:32rem;width:56rem;font-size:14rem;", "Clear", function () {
            input.value = "";
            showFamilies();
        });
        var results = box(content, column);
        var family = null, offset = 0;
        var pageSize = 8;
        function showFamilies() {
            family = null;
            offset = 0;
            render();
        }
        function openFamily(name) {
            family = name;
            offset = 0;
            render();
        }
        function choose(value) {
            select(group, value);
            render();
        }
        function directory() {
            var current = selected[group];
            if (current) {
                row(results, "Selected", finishName(current), finishIcon(current), function () {
                    openFamily(catalog[current - 1][0]);
                });
            }
            box(results, muted + "margin:12rem 2rem 1rem;", "Browse by material");
            Object.keys(families).sort().forEach(function (name, i) {
                var b = button(pair(results, i), line + half(i) + "height:38rem;padding:0 7rem;", "",
                    function () { openFamily(name); });
                picture(b, finishIcon(families[name][0]), 26, 26);
                box(b, grow + "margin-left:8rem;font-size:15rem;", name);
            });
        }
        function matches(query) {
            var terms = query.split(/\s+/);
            var ids = [];
            catalog.forEach(function (entry, i) {
                var text = (entry.join(" ") + " " + (keywords[entry[0]] || "")).toLowerCase();
                if (terms.every(function (word) { return text.indexOf(word) !== -1; })) ids.push(i + 1);
            });
            return ids;
        }
        function swatches(ids) {
            var nav = box(results, line + "margin-top:10rem;height:32rem;");
            if (family) {
                box(nav, grow + "font-weight:700;", family);
                button(nav, center + "height:32rem;padding:0 10rem;font-size:14rem;color:" + accent + ";", "All materials", showFamilies);
            } else {
                box(nav, grow + muted, ids.length + (ids.length === 1 ? " finish" : " finishes"));
                if (ids.length > pageSize) {
                    var arrow = center + "width:40rem;height:32rem;font-size:21rem;";
                    button(nav, arrow, "‹", function () {
                        offset = offset ? offset - pageSize : Math.floor((ids.length - 1) / pageSize) * pageSize;
                        render();
                    });
                    box(nav, center + "width:72rem;font-size:14rem;", (1 + offset / pageSize) + " / " + Math.ceil(ids.length / pageSize));
                    button(nav, arrow, "›", function () {
                        offset = offset + pageSize < ids.length ? offset + pageSize : 0;
                        render();
                    });
                }
            }
            if (!ids.length) hint(results, "Try a material or colour, like oak or blue.");
            ids.slice(offset, offset + pageSize).forEach(function (value, i) {
                var chosen = selected[group] === value;
                var tile = button(pair(results, i), line + half(i) + "padding:6rem;border:2rem solid " +
                    (chosen ? accent : ink) + ";", "", function () { choose(value); }, chosen ? active : ink);
                picture(tile, finishIcon(value), 50, 50);
                var label = box(tile, column + grow + "margin-left:7rem;");
                if (!family) box(label, muted, catalog[value - 1][0]);
                box(label, "font-size:15rem;font-weight:700;", catalog[value - 1][1]);
            });
        }
        function render() {
            clear(results);
            layout();
            var query = input.value.trim().toLowerCase();
            reset.style.display = input.value ? "flex" : "none";
            if (!query && !family) directory();
            else swatches(query ? matches(query) : families[family]);
            if (group !== 9) {
                button(results, center + "height:36rem;margin-top:8rem;", "Automatic", function () { choose(0); },
                    selected[group] ? ink : active);
            }
        }
        input.oninput = showFamilies;
        ["keydown", "keyup", "keypress"].forEach(function (name) {
            input.addEventListener(name, function (e) { e.stopPropagation(); });
        });
        render();
    }

    var clipboardResult = __CLIP_RESULT__;
    overview();
    if (editing && !multi) {
        var grips = [1, 2].map(function (side) {
            var grip = add(document.body, "div", "position:absolute;display:none;z-index:44;pointer-events:auto;width:32rem;height:32rem;margin:-16rem;background-color:#167ab0;border:2rem solid white;border-radius:16rem;color:white;font-size:16rem;font-weight:700;align-items:center;justify-content:center;cursor:move;", side === 1 ? "L" : "R");
            grip.onmousedown = function (e) {
                e.stopPropagation();
                if (e.button === 0) engine.trigger("AutomaticStairs.Select", session, 7, side);
            };
            return grip;
        });
        window.asPositionGrips = function (x1,y1,x2,y2) {
            grips.forEach(function(g,i) {
                g.style.display = x1 === undefined ? "none" : "flex";
                g.style.left = (i ? x2 : x1) + "%";
                g.style.top = (i ? y2 : y1) + "%";
            });
        };
        window.asRemoveGrips = function () {
            grips.forEach(function(g) { if (g.parentNode) g.parentNode.removeChild(g); });
            window.asRemoveGrips = window.asPositionGrips = null;
        };
    }
    ["mousedown","mouseup","click","dblclick","wheel"].forEach(function (name) {
        panel.addEventListener(name, function (e) { e.stopPropagation(); });
    });
})(__STYLE__, __EDITING__, __SESSION__, __FINISHES__, __CATALOG__, __CONNECTED_RESULT__, __CONNECTED_COUNT__, __RANDOM_PARTS__);
