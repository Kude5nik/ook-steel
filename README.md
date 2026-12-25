# Ook Steel: steel connections for Revit

A pyRevit extension for Revit 2022–2027. It builds steel connections (plates, bolts, welds, cuts) between beams and columns that are already in your model. You do no strength calculation in it. It checks detailing rules (weld sizes, bolt spacing, edge distances) by EN 1993-1-8.

Author: [Instagram: @semko_paulo](https://www.instagram.com/semko_paulo). Free for everyone, also for paid projects; selling the plugin needs the author's consent (see [LICENSE](LICENSE)).

Only detailing is checked. The strength of a connection depends on the forces in the members and must be verified by calculation.

## Install

По-русски, с картинками: [docs/INSTALL.ru.md](docs/INSTALL.ru.md)

**1. Download [pyRevit](https://github.com/pyrevitlabs/pyRevit/releases)** (6.5.5 or newer; 7.1 works with Revit 2021–2027). Take the file `pyRevit_…_signed.exe`, without the words `admin` and `CLI`. The `admin` one installs for all users of the computer and needs administrator rights. The `CLI` one is only a command line tool and puts no buttons in Revit.

![Which pyRevit file to download](docs/install/en/1-download.png)

**2. Install it.** Nothing has to be changed or selected.

![The windows of the pyRevit installer](docs/install/en/2-installer.png)

**3. Open Revit** and press **Always Load**.

![Always Load](docs/install/en/3-always-load.png)

**4. Open the Extensions window:** tab **pyRevit** → title **pyRevit ▾** → **Extensions**.

![The button Extensions](docs/install/en/4-extensions-button.png)

**5. Paste this link** into **Git URL** and press **Add and install**. The buttons appear on the **Ook** tab.

```
https://github.com/SemkoPaulo/OokSteel.git
```

![Paste the link](docs/install/en/5-paste-link.png)

**If the link does not work:** [download the ZIP](https://github.com/SemkoPaulo/OokSteel/archive/refs/heads/main.zip) and copy the folder by hand. The folder is the same for both pyRevit installers and stays when pyRevit is updated. It appears after the first start of Revit with pyRevit.

```
%AppData%\pyRevit\Extensions
```

![Install from the ZIP](docs/install/en/6-zip.png)

**The names of the pyRevit buttons depend on the language of Revit.** The tab and the panel are called **pyRevit** in every language. In a Russian Revit:

| English | Russian |
|---|---|
| Extensions | Расширения |
| Git URL | URL Git |
| Add and install | Добавить и установить |
| Update | Обновить |
| Reload | also Обновить: two buttons have the same name, with different icons |
| Settings → Custom extension directories | Настройки → Каталоги пользовательских расширений |

The buttons of Ook Steel itself are in English in every Revit.

In Revit 2023–2026 the plugin prepares its families for your version right after the installation. It takes about ten seconds and happens once per Revit version; save your open model before the installation. For Revit 2022 and 2027 the families are ready.

Use one way only. If the plugin is installed twice, it tells you where the copies are.

If a new Revit version is installed later, run the pyRevit installer once more so that pyRevit appears in it. The plugin itself needs nothing.

## Update

- **Installed by Git URL:** on the tab **pyRevit** click the title **pyRevit ▾** and press **Update**, then restart Revit ([picture](docs/install/en/7-update.png)).
- **Installed from the ZIP:** close Revit, delete the old folder `OokSteel.extension` and put the new one in its place. Do not copy the new one over the old one: buttons that no longer exist would stay on the ribbon.

Your connections and templates are stored in the project, so nothing is lost. The version is written at the top of the sizes window.

## Remove

Tab **pyRevit** → **pyRevit ▾** → **Extensions**, select **OokSteel** in the list and press **Remove Extension**. Installed from the ZIP: close Revit and delete the folder `OokSteel.extension`. The connections in your projects stay as ordinary families. **Disable** in the same window only switches the plugin off.

## Beam to Column

1. Press **Beam to Column**.
2. Click the column and the beam, in any order. A beam that stands vertically (within 0.5°) counts as a column.
3. Choose the connection type. The recommended types come first, with an olive frame and the reason. Then come the other types that fit, and then, in grey, those that do not fit these members, with the reason. **Hide unsuitable types** leaves the grey ones out. Each card is labelled **Pinned** or **Rigid**, and the buttons on top show only one kind. Point at a card to read its description and limits.
4. Check the sizes. They are set from the member sizes; the main ones are highlighted. Sizes of parts that are switched off are hidden, and **Show additional sizes** shows the secondary ones. The present sizes are also written on the drawing. A value you type yourself stays: its **Auto** tick goes off and only you can switch it on again. Give one size (plate length, bolt pitch or edge distance) and the others follow, with the bolt pitch in steps of 5 mm. Sizes that you set yourself and that do not add up are reported in red. A failed check says what has happened and what is needed, in one of three kinds: ✖ cannot be built, § a norm is not met, ▲ advice. Click it to see which sizes to change. The reason why **Create** is off stands above the button. **Show all checks** lists the passed ones too. **Fix** beside a failed check finds up to three sets of sizes that pass, the nearest first. **Build anyway** appears when only a requirement of a norm is not met: the connection is built and keeps the red status.
5. Press **Create**. The whole connection is one undo step: **Ctrl+Z**.

**Several beams at one column:** select the column with its beams (up to 6). For an I column with main beams at its flanges and secondary beams at its web, the plugin offers common nodes (K1 to K5) that set all the beams in one step, in the middle of the column and at its top, also for sloped roofs. For a tube column, K6 gives every beam round it a fin plate. Otherwise set the type and the sizes beam after beam, then all connections are built together and checked for overlaps. You can also build them one after another: at a place that already has a node the plugin asks whether to build one node for all the beams or to keep the types of the old one. Column stiffeners at the same level are made once and used by both connections. If a type for several beams could take the beams already connected beside it (D1, D2, S1m to S3m, C1m to C3m), the plugin offers one connection for all of them. If parts of the new connection overlap a neighbouring one, a message says which parts, what to do, and lets you choose another type, remove the connection or keep it and correct it by hand; its status stays red.

**Many connections at once:** select the members with a box before pressing the button. The plugin finds every place where a beam meets a column and builds the chosen type at each place.

**Templates:** a template keeps the sizes of one connection type under a name, for example "R1-T1". Make and assign it in **Node Manager**: select a line with connections and press **Make a template…**. The sizes window shows the template only for connections that follow one. For repeating nodes you usually need no template: see the node types in "Already in the project".

## Node types

Every node gets a type by itself, like the types of a Revit family: the first K2 is **K2-1**, one with other sizes **K2-2**. A type holds the sections, all connections of the node and their sizes. You can rename it in **Node Manager**.

- **Place it again:** select a column and beams of the same sections at the same angles. The row **Already in the project** stands above the recommended types and shows how many such nodes there are. A click places the node at once, without the sizes window; it works for many places too.
- **Change it:** after **Edit Node** the plugin asks once: change all K2-1, or only this one as a new type.
- **Change parts by hand:** move, turn, resize, delete or copy parts of a node with the usual Revit tools. After the first change a small panel appears and does not disturb you. When you are ready, press its button (or **Edit Node**) and choose: apply the changes to all the same nodes, save them as a new type, or put the node back as it was. A plate that you delete takes its welds and its bolts along. The plugin does not check sizes changed by hand, and such a type can be placed only at the same sections, angles and number of beams. A new part is noticed when it is a copy of a part of the node.
- **Select Node** selects all parts of a node by any one of them.
- Parts copied with Revit's own **Copy** are not a connection: the beams there are not cut. Place the type instead.

## Edit Node

Press the button and click any plate, bolt or weld of a connection. You can change its values and rebuild it, delete it, or **Replace with another…** type; then you choose what is replaced: the whole node, only this connection, or all nodes of this type. **Cancel** brings the old node back. After a change the plugin asks whether to change all nodes of the same type or only this one.

## Node Views

You get drawing views of one node: sections from the sides of the ViewCube and a cropped 3D view, all with your name ("Node 1 A", "Node 1 B", "Node 1 3D").

- Select a part of a node, or any objects, then press the button.
- Or crop a 3D view with its section box, select nothing and press the button.

You can pick the scale, the sides and whether to turn the views to the column. Run it again to update the same views.

Beams and columns cut off by the view get break lines. To add dimensions, open one of the sections and press **Dimensions**: you get bolt spacing, edge distances, plate sizes and gaps on this view. At the first use after a file is opened you choose a dimension type of your project, afterwards this type is used at once. The arrow under the button changes the type, to remove them, select them in the view and delete them; your own dimensions stay. In crowded nodes some dimensions have to be moved by hand.

## Welds

This button switches the welds of the open view on and off. In a 3D view it shows or hides the weld bodies. In a plan, section, elevation or detail it draws the weld symbols, sized for the view scale: ticks mean shop welds and crosses mean site welds. Press it again to remove them. After you change the view scale, switch the welds off and on.

## Section Colors

This button colours columns, beams, plates, bolts and welds with view filters: by the role of each part (columns, beams, ribs, end plates and so on) or by section and thickness. You get the same colours in 3D views, plans and sections. Materials are not changed. By default only the open view is coloured; tick the other views below. A click on a colour of the ribbon on top changes it for all parts of that kind, a click on the colour of a line only for that line.

## Node Manager

**Check all connections** at the top of the window checks every connection again and colours its parts in the open view: green OK, yellow warnings, red errors. A list shows every connection with remarks and what they are; a click selects and shows it in the model. Tick **Checked by me** at a yellow one that you have looked at: it turns green until its sizes or remarks change. A connection corrected by hand is yellow, because the plugin does not check sizes changed by hand. While the colours are shown, Node Manager has a button to switch them off.

You see the node types with the number of their nodes: select them, replace all of them with another node (**Replace node…**), rename a type, delete an unused type or its connections. Below stands every template with its connections. Here you can make a template from connections, edit a template (all its connections are rebuilt), replace its connections with another type, select them, detach one from its template, rename or delete a template. The window shows only the actions that suit the selected line.

**All connection types…** shows every connection type with its picture, one tab per category, without picking any members. Each card says how many such connections the model has.

## Schedules

Press **Add schedule** at the top of **Node Manager** and choose bolts, plates, angles (total length in metres, or every length) or welds. The menu shows which parts your own schedules already list, so nothing is counted twice; it looks at the content, so a renamed, edited or copied schedule is recognised too. The new schedules are ordinary Revit schedules in English: rename them, change columns, standards and names as you like.

Plates, angles, bolts and welds share the same parameters, so they fit in ordinary Revit schedules:

| Parameter | Content |
|---|---|
| Standard, Profile Name | standard and name of plates, angles and bolts; type values, change them to your own norms, the plugin keeps your text |
| Ook Weld Standard, Ook Weld Name | the same for welds; separate, so that welds do not come into your schedules of bolts |
| Count by Metres | tick of the angles: running metres instead of single lengths |
| Strength Class | class of the bolt |
| Part Length | length of the plate, bolt or weld |
| Assembly Mark | free for you |
| Ook Mass | mass of the part; for a bolt with its nut and washers |
| Ook Total Mass | the same value again, for a second column with totals |
| Ook Size | size in one text, for example 20x165x450, M20x65 or z8 for a weld |
| Ook Status, Ook Ship Mark, Ook Part Role | result of the check, shipping piece, role in the connection |

After you change a part by hand, press **Check all connections**: length, mass and size are measured again.
