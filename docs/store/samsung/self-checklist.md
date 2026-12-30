# Samsung Self Checklist 3.048

The app compared with each point on 2026-12-30. "Tested" means in a browser with the engine of the 2019
TVs (Chromium 63) and a simulated player: **nothing here has been checked on a real TV yet.**

| Points | Subject | Result |
| --- | --- | --- |
| 1 | App description document | **Missing**: content written in [README.md](README.md), Samsung's template not filled in |
| 2, 3, 6 | Test account, Samsung test addresses | **Missing**: needs a public server and an account valid for 5 years |
| 5, 18, 151, 152 | Features and menus match the document | Met by the text in README.md; check again with the final document |
| 7, 27, 28, 40, 131, 140–148, 203, 204 | Volume, mute, TV sound | TV only. The app doesn't touch the volume |
| 8, 45, 132, 133, 138, 139, 154, 191, 192 | Remote control keys | Tested. Keys without a function are not registered. Menu, Info and Smart Hub: TV only |
| 9, 195 | No screensaver during video | The app asks for it, and allows it again when paused. Effect: TV only |
| 10, 157, 160, 181, 185, 187, 188, 193 | One visible focus, four arrows | Tested |
| 11, 150 | Language follows the TV menu | Tested in the browser. While the app is open: TV only |
| 12–14, 16, 136, 158, 167 | Navigation, Return, exit question | Tested, also with random keys |
| 15, 135 | Exit key, opening again | TV only. The system handles Exit |
| 17, 19, 155, 156, 161, 172, 175–180 | Layout and UX guide | Checked on screenshots |
| 20, 29–33, 164, 165 | Previews, games, slideshow | Not applicable, except that each cover opens its own movie |
| 21, 162, 163, 170 | Long text and lists scroll, with a bar | Tested. One-line names are cut with "…"; three lines on the details screen |
| 22, 23, 149, 186, 189 | Loading indicator, feedback | Tested |
| 24–26, 35, 36, 116, 117, 190, 208 | Network loss and errors | Tested with a simulated network. Unplugging the cable: TV only |
| 34, 42, 196, 205 | Playback quality, sound in sync | TV only |
| 37, 41, 184, 197–202, 206, 207, 210–214, 217 | Playback controls, progress, resume | Tested for movies and episodes. Live channels can't be paused: their banner shows the channel and the programme |
| 38, 39, 43 | Picture ratio, status, popups on top | The app asks for the original ratio. Confirm on the TV |
| 44, 89–96, 153 | Typing, empty search | Tested with a simulated keyboard. TV keyboard: TV only |
| 47, 53, 55–58 | Account | Tested. There is one account, always remembered until it is removed |
| 48, 60, 115 | Nothing left after reinstalling | TV only. The system removes the app's data |
| 4, 49–52, 54, 59, 83–88, 126, 218 | Ticker, activation, payments, parental control, games, ads | Not applicable |
| 61–82, 215, 216 | Captions | Recommended only, and not offered. Don't declare captions in the store. The United States requires them |
| 102, 103 | A mouse connected to the TV | Tested: no pointer, and clicks do nothing. A real mouse: TV only |
| 46, 104, 107–110, 182, 183 | Using the app with a mouse | Not applicable: the app is for the remote only (`pointing-device-support="disable"`) |
| 105, 106 | Smart Control, mouse on the TV keyboard | TV only |
| 97–101, 137 | Physical keyboard, Smart Control | TV only |
| 111–114 | Multitasking | Leaving during a video goes back to the previous screen, as Samsung asks. Effect: TV only |
| 118, 123–125 | Signature, same ID and certificate, forbidden privileges | No forbidden privilege is declared. The signature files are added when signing |
| 119 | File names | Met; `npm run build` stops on a refused name |
| 120–122, 127 | `config.xml` tags and version | Met |
| 128–130, 134 | Speed, idle time | TV only. An unresponsive server is reported after up to 30 seconds; 20 is recommended |
| 159 | Special characters | Portuguese and symbols checked. Names in other alphabets use the TV's fonts: TV only |
| 166, 209 | Missing covers | Tested: the name is shown instead |
| 171 | Nothing selectable above or below a scrolling list | **Not met, recommended only.** The tabs are above the category list |
| 168, 169, 194 | Icons 512x423 and 1920x1080 | Met |
| 173, 174 | Minimum sizes for 2015 and 2016 TVs | **Not met, recommended only.** Buttons are 72 px high and text is 23 to 34 px at 1080p; Samsung suggests 108 px and about 31 px |
