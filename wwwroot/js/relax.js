(() => {
    const page = document.querySelector('.lumi-relax-page');
    if (!page) return;

    const hero = page.querySelector('#relaxHero');
    const canvas = hero.querySelector('#fx');
    const context = canvas.getContext('2d');
    const nowLabel = hero.querySelector('#nowLabel');
    const volume = hero.querySelector('#relax-volume');
    const soundButtons = [...hero.querySelectorAll('.sound[data-sound]')];
    const audios = new Map([...hero.querySelectorAll('audio[data-audio]')].map(audio => [audio.dataset.audio, audio]));
    const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
    const audioStorageKey = 'lumi-relax-volume';
    const videoFadeMs = 1000;
    const audioFadeMs = 1000;
    const audioFades = new Map();
    let selectedSound = 'none';
    let activeAudio = null;
    let soundRequest = 0;
    let parts = [];
    let particleFrame = null;
    let width = 0;
    let height = 0;

    function loadMedia(element) {
        if (!element.hasAttribute('src') || element.error) element.src = element.dataset.src;
    }

    function createVideoPlayer(video) {
        const secondVideo = video.cloneNode(true);
        video.after(secondVideo);
        const player = {
            clips: [video, secondVideo], index: 0, active: false, crossfading: false, revision: 0, timer: null
        };
        for (const clip of player.clips) {
            clip.loop = true;
            clip.muted = true;
            clip.addEventListener('error', () => clip.classList.remove('live'));
            clip.addEventListener('timeupdate', () => {
                if (!player.active || player.crossfading || player.clips[player.index] !== clip) return;
                const fadeSeconds = videoFadeMs / 1000;
                if (Number.isFinite(clip.duration) && clip.duration > 2 * fadeSeconds &&
                    clip.duration - clip.currentTime <= fadeSeconds) {
                    crossfadeVideo(player);
                }
            });
        }
        return player;
    }

    const players = new Map([...hero.querySelectorAll('.hero-bg video')].map(video =>
        [video.dataset.sound, createVideoPlayer(video)]));

    function startVideo(player) {
        if (player.active) return;
        clearTimeout(player.timer);
        player.active = true;
        player.clips[1 - player.index].pause();

        const clip = player.clips[player.index];
        const revision = player.revision;
        loadMedia(clip);
        clip.play().then(() => {
            if (player.revision === revision) clip.classList.add('live');
        }).catch(() => {
            if (player.revision === revision) clip.classList.remove('live');
        });
    }

    function stopVideo(player) {
        if (!player.active) return;
        player.active = false;
        player.crossfading = false;
        player.revision++;
        clearTimeout(player.timer);
        for (const clip of player.clips) clip.classList.remove('live');
        player.timer = setTimeout(() => {
            for (const clip of player.clips) clip.pause();
        }, videoFadeMs);
    }

    async function crossfadeVideo(player) {
        const outgoing = player.clips[player.index];
        const nextIndex = 1 - player.index;
        const incoming = player.clips[nextIndex];
        const revision = player.revision;
        player.crossfading = true;
        loadMedia(incoming);
        incoming.currentTime = 0;
        try {
            await incoming.play();
        } catch {
            if (player.revision === revision) player.crossfading = false;
            return;
        }

        if (player.revision !== revision) return;
        player.index = nextIndex;
        incoming.classList.add('live');
        outgoing.classList.remove('live');
        player.timer = setTimeout(() => {
            outgoing.pause();
            player.crossfading = false;
        }, videoFadeMs);
    }

    function updateBackground() {
        for (const [key, player] of players) {
            if (key === selectedSound && !reducedMotion.matches) startVideo(player);
            else stopVideo(player);
        }
        seedParticles();
    }

    function cancelAudioFade(audio) {
        const frame = audioFades.get(audio);
        if (frame !== undefined) cancelAnimationFrame(frame);
        audioFades.delete(audio);
    }

    function stopAudio(audio) {
        cancelAudioFade(audio);
        audio.pause();
        audio.muted = true;
    }

    function fadeAudio(audio, target, onComplete) {
        cancelAudioFade(audio);
        const start = audio.volume;
        if (start === target) {
            onComplete?.();
            return;
        }
        const startedAt = performance.now();

        function step(now) {
            const progress = Math.max(0, Math.min(1, (now - startedAt) / audioFadeMs));
            audio.volume = start + (target - start) * progress;
            if (progress < 1) {
                audioFades.set(audio, requestAnimationFrame(step));
            } else {
                audioFades.delete(audio);
                onComplete?.();
            }
        }

        audioFades.set(audio, requestAnimationFrame(step));
    }

    function stopOtherAudio() {
        for (const audio of audios.values()) {
            if (audio !== activeAudio) stopAudio(audio);
        }
    }

    function reportAudioError(audio) {
        if (audio !== activeAudio) return;
        stopAudio(audio);
        nowLabel.textContent = 'Không phát được âm thanh. Hãy chọn lại để thử.';
    }

    async function selectSound(button) {
        const key = button.dataset.sound;
        const nextAudio = audios.get(key) ?? null;
        if (key === selectedSound && (!nextAudio || !nextAudio.paused)) return;

        const request = ++soundRequest;
        const previousAudio = activeAudio;
        activeAudio = nextAudio;
        selectedSound = key;
        hero.dataset.sound = key;
        for (const control of soundButtons) control.setAttribute('aria-pressed', String(control === button));
        updateBackground();

        if (!nextAudio) {
            stopOtherAudio();
            nowLabel.textContent = button.dataset.nowPlaying;
            return;
        }

        if (previousAudio && previousAudio !== nextAudio) {
            if (previousAudio.paused || previousAudio.muted || previousAudio.readyState < HTMLMediaElement.HAVE_CURRENT_DATA) {
                stopAudio(previousAudio);
            } else {
                fadeAudio(previousAudio, 0, () => stopAudio(previousAudio));
            }
        }

        cancelAudioFade(nextAudio);
        if (nextAudio.paused) nextAudio.volume = 0;
        nextAudio.muted = Number(volume.value) === 0;
        loadMedia(nextAudio);
        nowLabel.textContent = 'Đang tải âm thanh…';
        try {
            await nextAudio.play();
        } catch {
            if (request === soundRequest) reportAudioError(nextAudio);
            return;
        }

        if (request !== soundRequest) return;
        nowLabel.textContent = button.dataset.nowPlaying;
        fadeAudio(nextAudio, Number(volume.value));
    }

    for (const button of soundButtons) button.addEventListener('click', () => selectSound(button));
    for (const audio of audios.values()) audio.addEventListener('error', () => reportAudioError(audio));

    try {
        const savedVolume = localStorage.getItem(audioStorageKey);
        if (savedVolume !== null && Number.isFinite(Number(savedVolume))) volume.value = savedVolume;
    } catch { /* Keep the default volume if storage is unavailable. */ }

    volume.addEventListener('input', () => {
        const value = Number(volume.value);
        stopOtherAudio();
        if (activeAudio) {
            cancelAudioFade(activeAudio);
            activeAudio.muted = value === 0;
            activeAudio.volume = value;
        }
        try { localStorage.setItem(audioStorageKey, volume.value); } catch { /* Storage may be unavailable. */ }
    });


    function setSize() {
        if (!context) return;
        const ratio = Math.min(window.devicePixelRatio || 1, 2);
        width = hero.offsetWidth;
        height = hero.offsetHeight;
        canvas.width = width * ratio;
        canvas.height = height * ratio;
        context.setTransform(ratio, 0, 0, ratio, 0, 0);
        seedParticles();
    }

    function random(min, max) { return min + Math.random() * (max - min); }

    function seedParticles() {
        if (!context) return;
        cancelAnimationFrame(particleFrame);
        parts = [];
        const mode = reducedMotion.matches ? 'none' : selectedSound;
        if (mode === 'rain') for (let i = 0; i < 420; i++) parts.push({ x: random(0, width), y: random(0, height), l: random(10, 26), v: random(9, 16), a: random(.18, .6) });
        if (mode === 'fire') for (let i = 0; i < 140; i++) parts.push({ x: random(0, width), y: random(0, height), r: random(.8, 2.8), v: random(.4, 1.6), w: random(0, 6.28), a: random(.4, 1) });
        if (mode === 'music') for (let i = 0; i < 46; i++) parts.push({ x: random(0, width), y: random(0, height), r: random(14, 60), v: random(.1, .4), a: random(.05, .22), h: Math.random() < .5 ? '255,205,150' : '235,160,180' });
        canvas.classList.toggle('show', parts.length > 0);
        if (parts.length) particleFrame = requestAnimationFrame(drawParticles);
    }

    function drawParticles() {
        const mode = selectedSound;
        context.clearRect(0, 0, width, height);
        if (mode === 'rain') {
            context.lineCap = 'round';
            for (const particle of parts) {
                context.strokeStyle = `rgba(200,220,240,${particle.a})`;
                context.lineWidth = 1.3;
                context.beginPath();
                context.moveTo(particle.x, particle.y);
                context.lineTo(particle.x - particle.l * .18, particle.y + particle.l);
                context.stroke();
                particle.y += particle.v;
                particle.x -= particle.v * .18;
                if (particle.y > height) { particle.y = -30; particle.x = random(0, width + 60); }
            }
        }
        if (mode === 'fire') {
            for (const particle of parts) {
                const glow = context.createRadialGradient(particle.x, particle.y, 0, particle.x, particle.y, particle.r * 4);
                glow.addColorStop(0, `rgba(255,210,130,${particle.a})`);
                glow.addColorStop(1, 'rgba(255,120,40,0)');
                context.fillStyle = glow;
                context.beginPath();
                context.arc(particle.x, particle.y, particle.r * 4, 0, Math.PI * 2);
                context.fill();
                particle.y -= particle.v;
                particle.w += .03;
                particle.x += Math.sin(particle.w) * .5;
                particle.a *= .998;
                if (particle.y < -10 || particle.a < .05) { particle.y = height + 10; particle.x = random(0, width); particle.a = random(.4, 1); }
            }
        }
        if (mode === 'music') {
            for (const particle of parts) {
                const glow = context.createRadialGradient(particle.x, particle.y, 0, particle.x, particle.y, particle.r);
                glow.addColorStop(0, `rgba(${particle.h},${particle.a})`);
                glow.addColorStop(.7, `rgba(${particle.h},${particle.a * .6})`);
                glow.addColorStop(1, `rgba(${particle.h},0)`);
                context.fillStyle = glow;
                context.beginPath();
                context.arc(particle.x, particle.y, particle.r, 0, Math.PI * 2);
                context.fill();
                particle.y -= particle.v;
                particle.x += Math.sin(particle.y / 80) * .2;
                if (particle.y < -particle.r) { particle.y = height + particle.r; particle.x = random(0, width); }
            }
        }
        particleFrame = requestAnimationFrame(drawParticles);
    }

    const phases = [
        { key: 'inhale', name: 'Hít vào', start: 0, end: 4000, from: .68, to: 1 },
        { key: 'hold', name: 'Giữ hơi', start: 4000, end: 8000, from: 1, to: 1 },
        { key: 'exhale', name: 'Thở ra', start: 8000, end: 14000, from: 1, to: .68 }
    ];
    const roundDuration = phases.at(-1).end;
    const roundChoices = hero.querySelectorAll('input[name="breath-rounds"]');
    const breath = {
        visual: hero.querySelector('#breath'),
        phase: hero.querySelector('#phase'),
        count: hero.querySelector('#count'),
        cycle: hero.querySelector('[data-cycle]'),
        message: hero.querySelector('[data-breath-message]'),
        start: hero.querySelector('#startBtn'),
        glow: hero.querySelector('.glow'),
        progress: hero.querySelector('.breath-progress'),
        patterns: [...hero.querySelectorAll('[data-breath-phase]')],
        rounds: Number(hero.querySelector('input[name="breath-rounds"]:checked').value),
        elapsed: 0,
        startedAt: null,
        frame: null
    };
    const breathControls = {
        idle: { label: 'Bắt đầu', message: 'Khi sẵn sàng, hãy bắt đầu.' },
        running: { label: 'Tạm dừng', message: '' },
        paused: { label: 'Tiếp tục', message: 'Bạn có thể tiếp tục khi thấy sẵn sàng.' },
        complete: { label: 'Bắt đầu lại', message: 'Bạn đã hoàn thành bài tập thở.' }
    };

    function updateText(element, text) {
        if (element.textContent !== text) element.textContent = text;
    }

    function renderBreath() {
        const completed = breath.elapsed >= breath.rounds * roundDuration;
        const round = completed ? breath.rounds : Math.floor(breath.elapsed / roundDuration) + 1;
        const timeInRound = completed ? roundDuration : breath.elapsed % roundDuration;
        const phase = phases.find(phase => timeInRound < phase.end) ?? phases.at(-1);
        const progress = (timeInRound - phase.start) / (phase.end - phase.start);
        const scale = phase.from + (phase.to - phase.from) * progress;

        updateText(breath.phase, phase.name);
        updateText(breath.count, `${Math.ceil((phase.end - timeInRound) / 1000)} giây`);
        updateText(breath.cycle, `Vòng ${round} / ${breath.rounds}`);
        breath.glow.style.setProperty('--breath-scale', scale.toFixed(4));
        breath.progress.style.setProperty('--breath-progress', `${(progress * 100).toFixed(2)}%`);
        for (const pattern of breath.patterns) {
            pattern.classList.toggle('on', breath.startedAt !== null && pattern.dataset.breathPhase === phase.key);
        }
    }

    function setBreathState(state) {
        const { label, message } = breathControls[state];
        breath.visual.dataset.state = state;
        breath.start.toggleAttribute('data-running', state === 'running');
        updateText(breath.start.querySelector('span'), label);
        updateText(breath.message, message);
        renderBreath();
    }

    function stopBreath(state) {
        cancelAnimationFrame(breath.frame);
        breath.frame = null;
        breath.startedAt = null;
        setBreathState(state);
    }

    function tickBreath(now) {
        const duration = breath.rounds * roundDuration;
        breath.elapsed = Math.max(0, Math.min(duration, now - breath.startedAt));
        if (breath.elapsed >= duration) {
            stopBreath('complete');
            return;
        }
        renderBreath();
        breath.frame = requestAnimationFrame(tickBreath);
    }

    breath.start.addEventListener('click', () => {
        const duration = breath.rounds * roundDuration;
        const now = performance.now();
        if (breath.startedAt !== null) {
            breath.elapsed = Math.min(now - breath.startedAt, duration);
            stopBreath(breath.elapsed === duration ? 'complete' : 'paused');
            return;
        }

        if (breath.elapsed >= duration) breath.elapsed = 0;
        breath.startedAt = now - breath.elapsed;
        setBreathState('running');
        breath.frame = requestAnimationFrame(tickBreath);
    });

    for (const choice of roundChoices) {
        choice.addEventListener('change', () => {
            breath.rounds = Number(choice.value);
            breath.elapsed = 0;
            stopBreath('idle');
        });
    }


    let articleRequest;

    async function loadArticleFilters(url, pushHistory) {
        articleRequest?.abort();
        const request = new AbortController();
        articleRequest = request;
        const current = page.querySelector('[data-relax-articles]');
        current.setAttribute('aria-busy', 'true');
        try {
            const response = await fetch(url.href, { signal: request.signal });
            if (!response.ok) throw new Error('Không thể tải bài viết.');
            const documentFragment = new DOMParser().parseFromString(await response.text(), 'text/html');
            const articles = documentFragment.querySelector('[data-relax-articles]');
            if (!articles) throw new Error('Không tìm thấy danh sách bài viết.');
            if (request.signal.aborted) return;
            current.replaceWith(articles);
            if (pushHistory) {
                history.pushState(null, '', url);
                const heading = articles.querySelector('#relax-articles-title');
                heading.tabIndex = -1;
                heading.focus({ preventScroll: true });
                heading.scrollIntoView();
            }
        } catch (error) {
            if (error.name !== 'AbortError') window.location.assign(url);
        } finally {
            if (!request.signal.aborted) current.removeAttribute('aria-busy');
        }
    }

    const routes = new Set([location.pathname, new URL(page.querySelector('[data-relax-filter]')?.href || location.href).pathname]);
    page.addEventListener('click', event => {
        const link = event.target.closest('a[data-relax-filter]');
        if (!link || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        const url = new URL(link.href);
        if (url.origin !== location.origin || !routes.has(url.pathname)) return;
        event.preventDefault();
        void loadArticleFilters(url, true);
    });
    window.addEventListener('popstate', () => {
        if (routes.has(location.pathname)) void loadArticleFilters(new URL(location.href), false);
    });

    setSize();
    setBreathState('idle');
    window.addEventListener('resize', setSize, { passive: true });
    reducedMotion.addEventListener('change', updateBackground);
})();
