(() => {
    const hero = document.getElementById('relaxHero');
    if (!hero) return;

    const canvas = document.getElementById('fx');
    const context = canvas?.getContext('2d');
    const nowLabel = document.getElementById('nowLabel');
    const volume = document.getElementById('relax-volume');
    const soundButtons = [...hero.querySelectorAll('.sound[data-sound]')];
    const audioElements = [...hero.querySelectorAll('audio[data-audio]')];
    const players = {};
    const FADE = 1;
    const audioStorageKey = 'lumi-relax-volume';
    const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
    let activeSound = null;
    let activeAudio = null;
    let mode = 'none';
    let parts = [];
    let width = 0;
    let height = 0;

    function createPlayer(video) {
        const key = video.dataset.sound;
        const secondVideo = video.cloneNode(true);
        video.dataset.player = 'A';
        secondVideo.dataset.player = 'B';
        video.after(secondVideo);

        const player = { key, elements: [video, secondVideo], current: 0, failed: false, on: false, switching: false };
        player.elements.forEach((element, index) => {
            element.addEventListener('error', () => {
                player.failed = true;
                element.classList.remove('live');
                console.warn('LUMI background video failed:', element.dataset.src, 'video.error.code:', element.error?.code ?? 'unknown');
            });
            element.addEventListener('playing', () => {
                if (player.on && element === player.elements[player.current]) element.classList.add('live');
            });
            element.addEventListener('timeupdate', () => {
                if (!player.on || element !== player.elements[player.current] || !element.duration) return;
                if (element.duration <= FADE * 2 + .5) {
                    if (element.duration - element.currentTime < .15) element.currentTime = 0;
                    return;
                }
                if (element.duration - element.currentTime <= FADE && !player.switching) crossfade(player, index);
            });
            element.addEventListener('ended', () => {
                if (player.on && element.duration <= FADE * 2 + .5) {
                    try { element.currentTime = 0; } catch { /* Wait for the media element to become seekable. */ }
                    element.play().catch(() => {});
                }
            });
        });
        players[key] = player;
    }

    hero.querySelectorAll('.hero-bg video[data-sound]').forEach(createPlayer);

    function loadPlayer(player) {
        player.elements.forEach(element => {
            if (!element.dataset.loaded) {
                element.preload = 'auto';
                element.src = element.dataset.src;
                element.dataset.loaded = 'true';
                element.load();
            }
        });
    }

    function startVideo(player) {
        if (!player || player.failed) return;
        player.on = true;
        player.switching = false;
        loadPlayer(player);
        const element = player.elements[player.current];
        element.play().catch(() => {});
    }

    function stopVideo(player) {
        if (!player) return;
        player.on = false;
        player.switching = false;
        player.elements.forEach(element => {
            element.classList.remove('live');
            window.setTimeout(() => { if (!player.on) element.pause(); }, 1200);
        });
    }

    function crossfade(player, outgoingIndex) {
        const incomingIndex = 1 - outgoingIndex;
        const outgoing = player.elements[outgoingIndex];
        const incoming = player.elements[incomingIndex];
        player.switching = true;
        try { incoming.currentTime = 0; } catch { /* The stream starts from zero when metadata is ready. */ }
        player.current = incomingIndex;
        incoming.play().then(() => {
            if (!player.on) {
                incoming.pause();
                incoming.classList.remove('live');
                player.switching = false;
                return;
            }
            outgoing.classList.remove('live');
            window.setTimeout(() => {
                outgoing.pause();
                player.switching = false;
            }, FADE * 1000 + 100);
        }).catch(() => {
            player.current = outgoingIndex;
            incoming.classList.remove('live');
            player.switching = false;
        });
    }

    function fadeAudio(audio, target, pauseAtZero = false) {
        if (!audio) return;
        const start = audio.volume;
        const startedAt = performance.now();
        function step(now) {
            const progress = Math.min(1, (now - startedAt) / 1000);
            audio.volume = Math.max(0, Math.min(1, start + (target - start) * progress));
            if (progress < 1) requestAnimationFrame(step);
            else if (pauseAtZero) audio.pause();
        }
        requestAnimationFrame(step);
    }

    function selectSound(key) {
        if (key === activeSound) return;
        mode = key;
        hero.dataset.sound = key;
        soundButtons.forEach(button => {
            const selected = button.dataset.sound === key;
            button.classList.toggle('on', selected);
            button.setAttribute('aria-pressed', String(selected));
        });
        const selectedButton = soundButtons.find(button => button.dataset.sound === key);
        if (selectedButton) nowLabel.textContent = selectedButton.dataset.nowPlaying;

        Object.values(players).forEach(player => player.key === key ? startVideo(player) : stopVideo(player));
        const oldAudio = activeAudio;
        const nextAudio = key === 'none' ? null : audioElements.find(audio => audio.dataset.audio === key);
        if (oldAudio && oldAudio !== nextAudio) fadeAudio(oldAudio, 0, true);
        if (nextAudio) {
            if (!nextAudio.dataset.loaded) {
                nextAudio.preload = 'auto';
                nextAudio.src = nextAudio.dataset.src;
                nextAudio.dataset.loaded = 'true';
                nextAudio.load();
            }
            nextAudio.volume = 0;
            nextAudio.play().then(() => fadeAudio(nextAudio, Number(volume.value))).catch(() => {});
        }
        activeAudio = nextAudio;
        activeSound = key;
        try { localStorage.setItem('lumi-relax-sound', key); } catch { /* Storage may be unavailable. */ }
        seedParticles();
    }

    soundButtons.forEach(button => button.addEventListener('click', () => selectSound(button.dataset.sound)));
    audioElements.forEach(audio => {
        audio.addEventListener('error', () => audio.pause());
        audio.volume = .55;
    });

    try {
        const savedVolume = localStorage.getItem(audioStorageKey);
        if (savedVolume !== null && Number.isFinite(Number(savedVolume))) volume.value = String(Math.max(0, Math.min(1, Number(savedVolume))));
    } catch { /* Keep the default volume if storage is unavailable. */ }
    volume.addEventListener('input', () => {
        const value = Number(volume.value);
        if (activeAudio && !activeAudio.paused) activeAudio.volume = value;
        try { localStorage.setItem(audioStorageKey, String(value)); } catch { /* Storage may be unavailable. */ }
    });

    function setSize() {
        if (!canvas || !context) return;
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
        if (!canvas || !context) return;
        parts = [];
        if (mode === 'rain') for (let i = 0; i < 420; i++) parts.push({ x: random(0, width), y: random(0, height), l: random(10, 26), v: random(9, 16), a: random(.18, .6) });
        if (mode === 'fire') for (let i = 0; i < 140; i++) parts.push({ x: random(0, width), y: random(0, height), r: random(.8, 2.8), v: random(.4, 1.6), w: random(0, 6.28), a: random(.4, 1) });
        if (mode === 'music') for (let i = 0; i < 46; i++) parts.push({ x: random(0, width), y: random(0, height), r: random(14, 60), v: random(.1, .4), a: random(.05, .22), h: Math.random() < .5 ? '255,205,150' : '235,160,180' });
        canvas.classList.toggle('show', mode !== 'none');
    }

    function drawParticles() {
        if (!context || reducedMotion.matches) return;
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
        requestAnimationFrame(drawParticles);
    }

    const phases = [
        { key: 'inhale', name: 'Hít vào', seconds: 4, className: '' },
        { key: 'hold', name: 'Giữ hơi', seconds: 4, className: '' },
        { key: 'exhale', name: 'Thở ra', seconds: 6, className: 'exhale' }
    ];
    const breath = {
        visual: document.getElementById('breath'),
        phase: document.getElementById('phase'),
        count: document.getElementById('count'),
        cycle: hero.querySelector('[data-cycle]'),
        message: hero.querySelector('[data-breath-message]'),
        start: document.getElementById('startBtn'),
        progress: hero.querySelector('[data-progress]'),
        patterns: [...hero.querySelectorAll('[data-breath-phase]')],
        index: 0,
        remaining: phases[0].seconds,
        rounds: 3,
        round: 1,
        running: false,
        done: false,
        timer: null
    };

    function renderBreath() {
        const current = phases[breath.index];
        breath.phase.textContent = current.name;
        breath.count.textContent = `${breath.remaining} giây`;
        breath.visual.className = `breath ${current.className}`.trim();
        breath.visual.dataset.state = breath.running ? current.key : 'idle';
        breath.visual.querySelector('.glow').style.transitionDuration = `${current.seconds}s`;
        breath.cycle.textContent = `Vòng ${breath.round} / ${breath.rounds}`;
        breath.progress.style.setProperty('--progress', `${((current.seconds - breath.remaining) / current.seconds) * 100}%`);
        breath.patterns.forEach(pattern => pattern.classList.toggle('on', breath.running && pattern.dataset.breathPhase === current.key));
    }

    function stopBreath(completed = false) {
        window.clearInterval(breath.timer);
        breath.timer = null;
        breath.running = false;
        breath.done = completed;
        breath.start.setAttribute('aria-pressed', 'false');
        breath.start.querySelector('span').textContent = completed ? 'Bắt đầu lại' : 'Bắt đầu';
        breath.start.querySelector('svg').innerHTML = '<path d="M8 5v14l11-7z" fill="currentColor" stroke="none"/>';
        breath.message.textContent = completed ? 'Bạn đã làm rất tốt.' : 'Bạn có thể tiếp tục khi thấy sẵn sàng.';
        renderBreath();
    }

    function tickBreath() {
        breath.remaining--;
        if (breath.remaining <= 0) {
            if (phases[breath.index].key === 'exhale') {
                if (breath.round >= breath.rounds) { stopBreath(true); return; }
                breath.round++;
            }
            breath.index = (breath.index + 1) % phases.length;
            breath.remaining = phases[breath.index].seconds;
        }
        renderBreath();
    }

    breath.start.addEventListener('click', () => {
        if (breath.running) { stopBreath(); return; }
        if (breath.done) {
            breath.done = false;
            breath.round = 1;
            breath.index = 0;
            breath.remaining = phases[0].seconds;
        }
        breath.running = true;
        breath.message.textContent = '';
        breath.start.setAttribute('aria-pressed', 'true');
        breath.start.querySelector('span').textContent = 'Tạm dừng';
        breath.start.querySelector('svg').innerHTML = '<rect x="6" y="5" width="4" height="14"/><rect x="14" y="5" width="4" height="14"/>';
        renderBreath();
        breath.timer = window.setInterval(tickBreath, 1000);
    });

    hero.querySelectorAll('input[name="breath-rounds"]').forEach(input => input.addEventListener('change', () => {
        breath.rounds = Number(input.value);
        breath.round = 1;
        breath.done = false;
        if (breath.running) stopBreath();
        renderBreath();
    }));

    hero.querySelectorAll('.chip[data-filter]').forEach(button => button.addEventListener('click', () => {
        const filter = button.dataset.filter;
        hero.querySelectorAll('.chip[data-filter]').forEach(chip => {
            const selected = chip === button;
            chip.classList.toggle('on', selected);
            chip.setAttribute('aria-pressed', String(selected));
        });
        document.querySelectorAll('.lumi-relax-page [data-article-category]').forEach(article => {
            article.hidden = filter !== 'all' && article.dataset.articleCategory !== filter;
        });
        document.querySelectorAll('.lumi-relax-page [data-category-section]').forEach(section => {
            section.hidden = filter !== 'all' && section.dataset.categorySection !== filter;
        });
    }));

    document.querySelectorAll('.lumi-relax-page [data-article-toggle]').forEach(button => button.addEventListener('click', () => {
        const content = document.getElementById(button.getAttribute('aria-controls'));
        const expanded = button.getAttribute('aria-expanded') === 'true';
        content.hidden = expanded;
        button.setAttribute('aria-expanded', String(!expanded));
        button.firstChild.textContent = expanded ? 'Đọc tiếp ' : 'Thu gọn ';
        button.querySelector('span').textContent = expanded ? '→' : '↑';
    }));

    setSize();
    renderBreath();
    soundButtons.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.sound === 'none')));
    if (!reducedMotion.matches) requestAnimationFrame(drawParticles);
    window.addEventListener('resize', setSize, { passive: true });
    reducedMotion.addEventListener?.('change', () => { if (!reducedMotion.matches) requestAnimationFrame(drawParticles); });
})();
