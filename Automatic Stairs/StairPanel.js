(function (style, editing, session, finishes, catalog) {
    var id = "automatic-stair-options";
    if (!document.body || document.getElementById(id)) return;
    function add(parent, tag, css, text) {
        var el = document.createElement(tag);
        el.style.cssText = css;
        if (text) el.textContent = text;
        parent.appendChild(el);
        return el;
    }
    var panel = add(document.body, "div", "display:flex;flex-direction:column;position:absolute;right:24rem;top:104rem;width:338rem;z-index:45;pointer-events:auto;color:white;background-color:rgba(23,34,43,0.97);border-radius:9rem;font-size:16rem;font-weight:500;overflow:hidden;");
    panel.id = id;
    var header = add(panel, "div", "display:flex;flex-direction:row;align-items:center;justify-content:space-between;background-color:#354959;padding:10rem 14rem;cursor:pointer;");
    add(header, "div", "font-size:19rem;font-weight:700;", editing ? "Edit staircase" : "Stair design");
    var toggle = add(header, "div", "font-size:20rem;color:#89dafa;", "−");
    var content = add(panel, "div", "display:flex;flex-direction:column;padding:0 12rem 12rem 12rem;");
    var open = true;
    header.onclick = function () {
        closeMenu(); open = !open;
        toggle.textContent = open ? "−" : "+";
        content.style.display = open ? "flex" : "none";
    };
    var gallery;
    function closeMenu() {
        if (gallery) panel.removeChild(gallery);
        gallery = null;
        content.style.display = "flex";
    }
    function design(i) { return ((style >> (i * 2)) & 3) | (((style >> (6 + i)) & 1) << 2); }
    var line = "display:flex;flex-direction:row;align-items:center;";
    var tile = "background-color:#384c59;margin:2rem;padding:6rem;border-radius:5rem;cursor:pointer;font-size:14rem;text-align:center;";
    function group(index, label, choices) {
        var selected = choices ? design(index) : (finishes >> ((index - 9) * 8)) & 255;
        if (!selected && index === 9) selected = design(1) + 1;
        function name(i) { return choices ? choices[i] : i ? catalog[i-1][1] : "Automatic"; }
        function src(i) {
            return "coui://automaticstairs/Finishes/" + (choices ? (index === 0 ? "r" : "s") + i : i ? i-1 : "auto") + ".png";
        }
        var row = add(content, "div", line + tile + "margin-top:7rem;");
        var image = add(row, "img", "width:42rem;height:42rem;border-radius:4rem;");
        var info = add(row, "div", "margin-left:10rem;flex-grow:1;text-align:left;");
        add(info, "div", "color:#abd3e7;font-size:13rem;", label);
        var current = add(info, "div", "font-size:16rem;font-weight:700;");
        add(row, "div", "margin-right:6rem;color:#89dafa;", "▼");
        function refresh() { image.src = src(selected); current.textContent = name(selected); }
        refresh();
        function menu(page) {
            closeMenu();
            content.style.display = "none";
            gallery = add(panel, "div", "display:flex;flex-direction:column;padding:8rem;");
            var bar = add(gallery, "div", line);
            add(bar, "div", tile, "‹ Back").onclick = closeMenu;
            add(bar, "div", "margin-left:12rem;font-weight:700;", label);
            if (!choices) {
                var count = catalog.length / 8;
                if (page < 0) {
                    for (var k = 0; k < count; k++) {
                        if (k % 2 === 0) var familyRow = add(gallery, "div", line);
                        add(familyRow, "div", tile + "width:156rem;padding:10rem 0;", catalog[k*8][0]).onclick = menu.bind(null,k);
                    }
                    return;
                }
                var nav = add(gallery, "div", line);
                add(nav, "div", tile + "width:36rem;", "‹").onclick = menu.bind(null,(page+count-1)%count);
                add(nav, "div", tile + "flex-grow:1;color:#89dafa;", catalog[page*8][0] + "  ▼").onclick = menu.bind(null,-1);
                add(nav, "div", tile + "width:36rem;", "›").onclick = menu.bind(null,(page+1)%count);
            }
            function option(parent, i) {
                var b = add(parent, "div", tile + line + "width:156rem;padding:5rem 3rem;font-size:13rem;");
                if (i === selected) b.style.backgroundColor = "#167ab0";
                add(b, "img", "width:48rem;height:48rem;margin-right:4rem;border-radius:4rem;").src = src(i);
                add(b, "div", "width:94rem;", name(i));
                b.onmouseenter = function () { b.style.opacity = "0.75"; };
                b.onmouseleave = function () { b.style.opacity = "1"; };
                b.onclick = function () {
                    selected = i;
                    refresh();
                    closeMenu();
                    engine.trigger("AutomaticStairs.Select", session, index, i);
                    if (index === 2) enableSpacing(i !== 2);
                };
            }
            var pair;
            for (var j = 0; j < (choices ? choices.length : 8); j++) {
                if (j%2 === 0) pair = add(gallery, "div", line);
                option(pair, choices ? j : page*8+j+1);
            }
            if (!choices && index !== 9) option(add(gallery, "div", line), 0);
        }
        row.onclick = function () { menu(choices || !selected ? 0 : Math.floor((selected-1)/8)); };
    }
    group(0, "Handrail design", ["Twin", "Picket", "Cable", "None", "Cross", "Slats", "Rustic", "Parapet"]);
    group(10, "Handrail finish");
    group(9, "Surface");
    group(2, "Support design", ["Pier", "Steel", "None", "Round", "Y-frame", "Trestle"]);
    group(11, "Support finish");

    function stepper(label, groupIndex, current, maximum, format) {
        var row = add(content, "div", "display:flex;flex-direction:row;align-items:center;margin:8rem 2rem 0 2rem;");
        add(row, "div", "flex-grow:1;color:#c1d4e1;font-size:15rem;", label);
        var control = "width:37rem;border-radius:5rem;background-color:#384c59;font-size:19rem;text-align:center;cursor:pointer;padding:5rem 0;";
        var minus = add(row, "div", control, "−");
        var value = add(row, "div", "width:84rem;text-align:center;font-size:16rem;font-weight:700;");
        var plus = add(row, "div", control, "+");
        var enabled = true;
        function set(index) {
            if (!enabled || index < 0 || index > maximum) return;
            if (current !== index) engine.trigger("AutomaticStairs.Select", session, groupIndex, index);
            current = index;
            value.textContent = format(index);
            minus.style.opacity = current === 0 ? "0.35" : "1";
            plus.style.opacity = current === maximum ? "0.35" : "1";
        }
        minus.onclick = function () { set(current - 1); };
        plus.onclick = function () { set(current + 1); };
        set(current);
        return function (active) {
            enabled = active;
            row.style.opacity = active ? "1" : "0.48";
            value.textContent = active ? format(current) : "Off";
        };
    }
    stepper("Stair width", 4, ((style >> 9) & 15) ^ 2, 12, function (i) { return (2 + i * 0.5).toFixed(1) + " m"; });
    var enableSpacing = stepper("Support spacing", 5, (style >> 13) & 31, 19, function (i) {
        return i === 0 ? "Ends only" : (2 + i * 2) + " m";
    });
    enableSpacing((((style >> 4) & 3) | (((style >> 8) & 1) << 2)) !== 2);
    var sides = add(content, "div", "display:flex;flex-direction:row;align-items:center;margin:9rem 2rem 0 2rem;");
    add(sides, "div", "flex-grow:1;color:#c1d4e1;font-size:15rem;", "Widen");
    var choices = [];
    function highlight(side) {
        choices.forEach(function (button, i) { button.style.backgroundColor = i === side ? "#167ab0" : "#384c59"; });
    }
    [1, 0, 2].forEach(function (i) {
        var button = add(sides, "div", "width:66rem;margin-left:4rem;border-radius:5rem;text-align:center;padding:7rem 0;cursor:pointer;font-size:15rem;", ["Both","Left","Right"][i]);
        choices[i] = button;
        button.onclick = function () { highlight(i); engine.trigger("AutomaticStairs.Select", session, 6, i); };
    });
    highlight((style >> 18) & 3);
    if (editing) {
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
        add(content,"div","margin:9rem 2rem 0;color:#adbfca;font-size:13rem;","Drag L or R to move one edge");
        var actions = add(content, "div", "display:flex;flex-direction:row;margin-top:10rem;");
        var fix = add(actions, "div", "flex-grow:1;margin:0 2rem;border-radius:5rem;text-align:center;padding:9rem 8rem;cursor:pointer;background-color:#286a73;", "Fix paths");
        fix.onclick = function () { engine.trigger("AutomaticStairs.Select", session, 8, 0); fix.textContent = "Rechecked"; };
        ["Revert", "Done"].forEach(function (label, i) {
            var button = add(actions, "div", "flex-grow:1;flex-basis:0;margin:0 2rem;border-radius:5rem;text-align:center;padding:9rem 0;cursor:pointer;font-weight:700;background-color:" + (i ? "#167ab0" : "#384c59") + ";", label);
            button.onclick = function () { engine.trigger("AutomaticStairs.Select", session, 3, i); };
        });
    } else add(content, "div", "margin:9rem 2rem 0 2rem;color:#adbfca;font-size:13rem;", "Use the normal cursor to edit placed stairs");
    var randomize = add(content, "div", tile + "margin-top:9rem;padding:9rem;font-size:16rem;font-weight:700;background-color:#496781;", "Randomize");
    randomize.onclick = function () { engine.trigger("AutomaticStairs.Select", session, 12, 0); };
    ["mousedown","mouseup","click","dblclick","wheel"].forEach(function (name) {
        panel.addEventListener(name, function (e) { e.stopPropagation(); });
    });
})(__STYLE__, __EDITING__, __SESSION__, __FINISHES__, __CATALOG__);

