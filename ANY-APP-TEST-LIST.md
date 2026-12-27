# My big test list (Any App)

Start: close Eychi, run `check.bat` (build + tests), then `install.bat`, then start Eychi.
Use test files and your Saved Messages only. Mark each: OK / WRONG / NOTHING. "Wrong click" matters most.

## A. Basic click (Notepad, Explorer, Settings)
1. Notepad in front: "Fayl menyusidan Saqlash ni tanla" (on English Windows also "choose Save As from the File menu"), then press Esc to close the dialog.
2. Explorer: "yangi papka tugmasini bos" (test folder).
3. Settings: "click System", then "bluetooth tugmasini bos" (see if it picks the menu row, not the switch).
4. "sozlamalarni bos" in an app that has a settings button (Telegram, Chrome).
5. "нажми кнопку Сохранить" in Notepad or Word.
6. Calculator: "click Seven", "click Plus", "click Equals".

## B. Other language than the app
7. English app, Uzbek words: "saqlash tugmasini bos".
8. Russian app, English words: "click Settings".
9. Say a name slightly wrong on purpose ("propertis").

## C. Twins and safety (most important)
10. A window with several "Edit" or "Delete" buttons: "click Edit". It must ASK which one.
11. Answer "ikkinchisi". It must press the second.
12. Again "click Edit", change the window, then "the second one". It must NOT click.
13. "delete tugmasini bos" on a test file. It must ask permission.
14. In Saved Messages: "yuborish tugmasini bos" with test text. It must ask.
15. Say a button that does not exist. No random click; the AI takes over.
16. Greyed button (Paste with empty clipboard). It must say it is greyed out.

## D. Search
17. Explorer: "shu yerda hisobot qidir".
18. Telegram: "qidiruvga Ali deb yoz" (must go to search, NOT the message box).
19. Settings: "search here for display".
20. A web page with its own search: "search here for Ronaldo" (must not use the address bar).
21. An app with no search (Calculator): it must not type anywhere.

## E. Fields
22. A form (contact, sign-up without password): "Ism maydoniga Ali yoz".
23. "type test into the Email field". It must not press Enter.
24. A password field: it must refuse.

## F. Old commands still work
25. "Chrome'ni och", "ovozni ko'tar", "pauza", "saqla", "orqaga", "yangi tab".
26. YouTube: "Youtube'da Ronaldo qidir", then like, pause.
27. Telegram: your usual write and send commands.

## G. Stress
28. Big window (Chrome with 20 tabs, big Excel): is it still fast? Note seconds.
29. Move the mouse while it works. It must stop or wait.
30. Press Esc while it works.
31. Say a command, then switch to another window at once. It must not click in the wrong window.
32. Minimized app in front, or a popup dialog open: "click OK".
33. Two sentences in one: "sozlamalar tugmasini bos va yopish tugmasini bos".
34. Same command 10 times in a row.

## H. Scrolling (stage 2)
35. Settings or a long Explorer folder: "click About" / name an item far down. It must scroll to it and press.
36. Same list, start at the bottom, ask for an item at the top.
37. Say a name that is not there. The list must go back where it was, without moving your mouse.
38. Very long web page: note how many seconds the "not there" case takes.

## I. Switches
39. Settings > Night light: "turn on the Night light switch" (or your Windows language), then say it again: must say "already".
40. Settings > Bluetooth: "Bluetooth tumblerini o‘chir", then "yoq".
41. Word: "Bold katagini..." or a dialog checkbox: check, then uncheck.
42. A switch that needs admin or is greyed: must not claim success.

## J. Where / screen text
43. "where is the Share button" / "saqlash tugmasi qayerda": red frame, no click.
44. An app that draws its own buttons (a game launcher, a custom installer): "click <word on screen>".
45. The same word twice on that screen: it must not guess.

## K. The three fixes
46. Settings or Explorer with a sidebar: ask for an item low in the MAIN list, then one that is only in the sidebar.
47. A name that does not exist in a very long list: it should give up in about 5 seconds and put the list back.
48. Russian text in an app with no buttons: "нажми Экспорт". Needs Windows Settings > Time & language > Language > add Russian (with text recognition).

## Send me
For each WRONG or NOTHING: what you said, which app, what happened, and `%LOCALAPPDATA%\Eychi\activity.log` + `voice.log`.
