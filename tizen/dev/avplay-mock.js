// Substituto do AVPlay para testar num browser. O servidor de desenvolvimento serve-o no lugar do
// webapis.js da TV; nunca entra no pacote. Pede mesmo o endereço ao servidor, e se ele responder
// mostra uma paisagem desenhada num <video>.
// Cumpre os estados que a Samsung documenta e falha onde a TV falha: o que for pedido fora de tempo dá
// exceção e fica em `mockMistakes`, que os testes exigem vazio.
(function () {
    let url = null;
    let state = 'NONE';
    let listener = {};
    let opened = 0;
    let video = null;
    // Relógio dos filmes: 90 minutos, a andar em tempo real.
    const LENGTH = 90 * 60 * 1000;
    let base = 0;
    let since = 0;
    let seeking = false;
    let preparing = false;
    let filling = false;
    const time = () => Math.min(LENGTH, base + (state === 'PLAYING' && !seeking && !filling ? Date.now() - since : 0));
    const mistakes = window.mockMistakes = [];
    // Para os testes: quanto demora um salto na TV.
    window.mockSeekDelay = 150;
    window.mockOpenDelay = 0;
    // Quanto tempo a TV fica a encher depois do play(), ainda sem imagem. Infinity é para sempre.
    window.mockFillDelay = 100;
    // Cada escolha de faixa que a app fez, como 'AUDIO 1'.
    window.mockSelected = [];
    const track = (index, type, info) => ({ index, type, extra_info: JSON.stringify(info || {}) });
    window.mockTracks = [track(0, 'VIDEO'), track(1, 'AUDIO', { language: 'por' }), track(2, 'AUDIO', { language: 'en' }),
        track(3, 'TEXT', { track_lang: 'por' }), track(4, 'TEXT', { track_lang: 'eng' }), track(5, 'TEXT', { track_lang: 'und' })];

    const error = (name) => ({ name, message: name + ' ' + url });
    function need(method, states) {
        if (states.indexOf(state) >= 0 && !seeking && !(preparing && method === 'play')) return;
        mistakes.push(method + ' em ' + state + (seeking ? ' a saltar' : preparing ? ' a preparar' : ''));
        throw error('InvalidStateError');
    }
    function drop(next) {
        opened++;
        state = next;
        seeking = preparing = filling = false;
        if (video) video.parentNode.removeChild(video);
        video = null;
    }

    function show() {
        const canvas = document.createElement('canvas');
        canvas.width = 640;
        canvas.height = 360;
        const c = canvas.getContext('2d');
        const mine = opened;
        let frame = 0;
        (function draw() {
            if (mine !== opened) return;
            const sky = c.createLinearGradient(0, 0, 0, 260);
            sky.addColorStop(0, '#1b2f52');
            sky.addColorStop(1, '#e08a5a');
            c.fillStyle = sky;
            c.fillRect(0, 0, 640, 360);
            c.fillStyle = '#ffd9a0';
            c.beginPath();
            c.arc(430, 170, 34, 0, 7);
            c.fill();
            // Duas serras a andar a velocidades diferentes: vê-se logo se o vídeo parou.
            [['#4a3d5e', 200, 46, 0.4], ['#1f2a3f', 262, 34, 1.1]].forEach(([color, height, size, speed]) => {
                c.fillStyle = color;
                c.beginPath();
                c.moveTo(0, 360);
                for (let x = 0; x <= 640; x += 8) {
                    const at = (x + frame * speed) / 90;
                    c.lineTo(x, height - size * Math.sin(at) - size * 0.5 * Math.sin(at * 2.3 + 1));
                }
                c.lineTo(640, 360);
                c.fill();
            });
            frame++;
            requestAnimationFrame(draw);
        }());
        video = document.createElement('video');
        video.id = 'mock-video';
        video.muted = true;
        video.srcObject = canvas.captureStream(25);
        video.style.cssText = 'position:absolute;left:0;top:0;width:1920px;height:1080px;object-fit:cover';
        document.body.insertBefore(video, document.body.firstChild);
        document.getElementById('avplayer').style.visibility = 'hidden';
        video.play().catch(() => {}); // Fechar logo a seguir interrompe-o, e é normal.
    }

    const OPEN = ['IDLE', 'READY', 'PLAYING', 'PAUSED'];
    let networkListener = () => {};
    // Para os testes: a rede da TV. `sessionStorage.mockOffline` faz a app arrancar sem rede.
    window.mockNetwork = (on) => networkListener(on ? 4 : 5);
    window.webapis = {
        network: {
            NetworkState: { GATEWAY_CONNECTED: 4, GATEWAY_DISCONNECTED: 5 },
            isConnectedToGateway: () => !sessionStorage.mockOffline,
            addNetworkStateChangeListener(value) { networkListener = value; },
        },
        appcommon: {
            AppCommonScreenSaverState: { SCREEN_SAVER_OFF: 0, SCREEN_SAVER_ON: 1 },
            setScreenSaver(value) { window.mockScreenSaver = value === 1; },
        },
        avplay: {
            open(value) {
                need('open', ['NONE', 'IDLE']);
                drop('IDLE');
                url = value;
                base = 0;
            },
            setListener(value) { listener = value; },
            setDisplayRect() { need('setDisplayRect', OPEN); },
            setDisplayMethod() { need('setDisplayMethod', OPEN); },
            setStreamingProperty() { need('setStreamingProperty', ['IDLE']); },
            getState: () => state,
            getTotalTrackInfo() {
                need('getTotalTrackInfo', ['READY', 'PLAYING', 'PAUSED']);
                return window.mockTracks;
            },
            setSelectTrack(type, index) {
                need('setSelectTrack', ['PLAYING']);
                if (type === 'AUDIO') window.mockAudio = index;
                window.mockSelected.push(type + ' ' + index);
            },
            prepareAsync(ok, fail) {
                need('prepareAsync', ['IDLE']);
                const mine = opened;
                preparing = true;
                listener.onbufferingstart();
                const refuse = () => {
                    if (mine !== opened) return;
                    preparing = false;
                    fail(error('PLAYER_ERROR_CONNECTION_FAILED'));
                };
                fetch(url).then((response) => {
                    if (response.body) response.body.cancel();
                    if (mine !== opened) return;
                    if (!response.ok) {
                        listener.onevent('PLAYER_MSG_HTTP_ERROR_CODE', String(response.status));
                        return refuse();
                    }
                    setTimeout(() => {
                        if (mine !== opened) return;
                        preparing = false;
                        state = 'READY';
                        ok();
                    }, window.mockOpenDelay);
                }, refuse);
            },
            play() {
                need('play', ['READY', 'PLAYING', 'PAUSED']);
                const first = !video && !filling;
                since = Date.now();
                state = 'PLAYING';
                if (!first) return;
                const mine = opened;
                filling = true;
                if (window.mockFillDelay === Infinity) return;
                setTimeout(() => {
                    if (mine !== opened) return;
                    filling = false;
                    since = Date.now();
                    listener.onbufferingcomplete();
                    show();
                }, window.mockFillDelay);
            },
            pause() {
                need('pause', ['PLAYING', 'PAUSED']);
                base = time();
                state = 'PAUSED';
            },
            seekTo(position, ok, fail) {
                need('seekTo', ['READY', 'PLAYING', 'PAUSED']);
                if (!(position > 0 && position < LENGTH)) {
                    mistakes.push('seekTo(' + position + ')');
                    return fail(error('PLAYER_ERROR_SEEK_FAILED'));
                }
                const mine = opened;
                const running = state !== 'READY';
                base = time();
                seeking = true;
                if (running) listener.onbufferingstart();
                setTimeout(() => {
                    if (mine !== opened) return;
                    seeking = false;
                    base = position;
                    since = Date.now();
                    if (running) listener.onbufferingcomplete();
                    ok();
                }, window.mockSeekDelay);
            },
            getCurrentTime: () => (state === 'NONE' ? 0 : time()),
            getDuration: () => (state === 'NONE' || state === 'IDLE' ? 0 : LENGTH),
            stop() { drop(state === 'NONE' ? 'NONE' : 'IDLE'); },
            close() { drop('NONE'); },
        },
    };
    // Para os testes: um canal ou um filme que o servidor corta, e um filme que chega ao fim.
    window.mockSubtitle = (text, duration, type) => listener.onsubtitlechange(String(duration), text, type || '0', []);
    window.mockEndStream = () => listener.onstreamcompleted();
    window.mockFinish = () => {
        base = LENGTH;
        listener.onstreamcompleted();
    };
}());
