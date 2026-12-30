# Samsung Apps TV: store listing

What to enter in the [TV Seller Office](https://seller.samsungapps.com/tv). The images are made by
`npm run images` in `tizen/`, with invented names only: no real channel, logo, club or movie.

| Field | Value |
| --- | --- |
| Title (must match `config.xml`) | Offside IPTV |
| Default language | English (US) |
| Tags | iptv player, xtream, video player |
| Privacy policy | `https://github.com/ricardofsc10/Offside-IPTV/blob/main/docs/privacy-samsung.md` |
| Contact | offsideiptv@gmail.com |
| Icon 512x423 | `icon-512x423.png` |
| Icon 1920x1080 | `logo-1920x1080.png` over `background-1920x1080.jpg` |
| Detail page background | `background-1920x1080.jpg` |
| Screenshots | `screenshot-1-….jpg` to `screenshot-4-….jpg` |

## Description (English)

> Offside IPTV is a player for the IPTV subscription you already have.
>
> THE APP DOES NOT INCLUDE ANY CHANNELS, MOVIES, SERIES OR PLAYLISTS, and it doesn't sell or
> recommend subscriptions. You need an account from a provider that uses Xtream Codes, and you should
> only use it with content you have the right to watch.
>
> • Live channels by category, with favorites, search and what's on now and next
> • Movies and series with covers, seasons and episodes, and continue watching
> • Audio and subtitle selection
> • Categories that you can move and hide
> • Made for the remote: every screen works with the arrows, OK and Back
> • English and Portuguese
> • No ads and no tracking. Your account details are only sent to your provider
>
> Free and open source (GPL-3.0).

## Description (Portuguese)

> O Offside IPTV é um leitor para a subscrição de IPTV que já tens.
>
> A APP NÃO TRAZ CANAIS, FILMES, SÉRIES NEM LISTAS, e não vende nem recomenda subscrições. Precisas de
> uma conta de um fornecedor que use Xtream Codes, e só a deves usar com conteúdos que tens o direito
> de ver.
>
> • Canais por categoria, com favoritos, pesquisa e o programa de agora e a seguir
> • Filmes e séries com capas, temporadas e episódios, e continuar a ver
> • Escolha de áudio e legendas
> • Categorias que podes mover e esconder
> • Feita para o comando: tudo funciona com as setas, OK e Voltar
> • Português e inglês
> • Sem publicidade nem seguimento. Os dados da conta só são enviados ao teu fornecedor
>
> Gratuita e de código aberto (GPL-3.0).

## UI description

Samsung only accepts its own
[template](https://developer.samsung.com/tv-seller-office/checklists-for-distribution/application-ui-description.html).
This is the content to copy into it, with the English screenshots.

**UI structure**

```
Sign in ── Channels ─┬─ Search ───────────┐
           │         ├─ Favorites ────────┼─ Channel list ── Live player
           │         └─ Category ─────────┘
           ├ Movies ─┬─ Search ───────────┐
           │         ├─ Continue watching ┼─ Covers ── Movie details ── Video player
           │         └─ Category ─────────┘
           ├ Series ─┬─ Search ───────────┐
           │         ├─ Continue watching ┼─ Covers ── Series details ── Video player
           │         └─ Category ─────────┘
           └ Settings ── Sign in (change account)
```

**Use cases**

1. *Sign in.* Press OK on Server, type the test server and press Done. Do the same for Username and
   Password. Press OK on Sign in. The channel categories appear.
2. *Watch a channel.* Press OK on a category, then OK on a channel. ↑ ↓ or Channel +/− change
   channel. OK shows the channel's name and what's on now and next. Back returns to the list.
3. *Add a favorite.* In a channel list, press → and then OK. The channel appears under Channels →
   Favorites.
4. *Search.* In Channels, Movies or Series, open Search, press OK, type at least two letters and
   press Done. Press ↓ to go to the results.
5. *Watch a movie.* In Movies, open a category and a movie, and press OK on Play. OK, ↑ or ↓ show the
   playback buttons with the focus on Pause; ← → skip 10 seconds. Back leaves; the details screen
   then offers Resume.
6. *Watch an episode.* In Series, open a series. ← → change season, ↑ ↓ choose the episode and OK
   plays it. The player also has Previous episode and Next episode.
7. *Choose audio and subtitles.* In the video player, press ↓ and go to Audio and subtitles. In a
   channel with several tracks, press →. ↑ ↓ choose and OK selects.
8. *Move or hide a category.* In Channels, Movies or Series, press → on a category. Move: ↑ ↓ move it,
   OK saves and Back cancels. Hide removes it from the list. Manage categories shows it again.
9. *Remove the account.* In Settings, choose Remove account and confirm with Yes.
10. *Exit.* Press Back on Channels, Movies, Series or the first Sign in screen and choose Yes.

**Remote control keys**

| Key | What it does |
| --- | --- |
| Arrows | Move the focus, and scroll a long summary. Category list: → opens the options. Live player: ↑ ↓ change channel, → opens audio and subtitles. Video player: ← → skip 10 seconds; with the buttons on screen, ↑ goes to the progress bar and ↓ to the buttons |
| OK | Opens the focused item. Live player: shows the banner. Video player: shows the buttons, then presses the focused one |
| Back | Returns to the previous screen. On a main screen, asks before closing the app |
| Channel +/− | Lists: one page up or down. Live player: next or previous channel |
| Play, Pause | Video player: pause and resume |
| Rewind, Fast forward | Video player: skip 10 seconds. Held on remotes that support it: previous or next episode |
| Stop | Both players: returns to the previous screen |
| Numbers, color keys | Not used |

**Language options:** English and Portuguese. The app follows the TV menu language: Portuguese on TVs
set to Portuguese, English on all others. Settings → Language can fix one of them or go back to "Same
as the TV".

## Still missing before submitting

The comparison with Samsung's checklist, point by point, is in [self-checklist.md](self-checklist.md).

- **Samsung's answer about partnership.** Without it, an app can only be published in the United
  States, and there Samsung also requires captions and text to speech (FCC rules), which this app
  doesn't have. So in practice nothing can be published before that answer.
- **Test accounts.** Samsung rejects apps with a sign-in that come without a working account. The Self
  Checklist asks for one that stays valid for at least 5 years, or 10 accounts per round of tests if
  the number of devices is limited. They need a public server with content that may be shown freely
  (at least 5 items to play). If that server filters by address, it has to let in the Samsung test
  addresses listed in the checklist.
- For European countries: the accessibility statement and the seller details that the
  [Seller Office](https://developer.samsung.com/tv-seller-office/guides/applications/entering-application-information.html)
  asks for.
- The template filled in, including its "Menus and functions" part: screenshots with each item
  labelled.
- Ask Samsung about `tizen.websetting`. The app uses it to identify itself to the IPTV server, and the
  launch checklist says it is no longer available.
