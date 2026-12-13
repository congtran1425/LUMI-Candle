(() => {
    const source = document.getElementById("analytics-trend-data");
    const canvas = document.querySelector("[data-analytics-canvas]");
    const context = canvas?.getContext("2d");
    if (!source || !context) return;

    const days = JSON.parse(source.textContent);
    if (days.length === 0) return;

    const plot = document.querySelector("[data-analytics-plot]");
    const frame = document.querySelector("[data-analytics-frame]");
    const control = document.querySelector("[data-analytics-modes]");
    const switches = [...control.querySelectorAll("button")];
    const empty = document.querySelector("[data-analytics-empty]");
    const tooltip = document.querySelector("[data-analytics-tooltip]");
    const currentDate = tooltip.querySelector("[data-current-date]");
    const previousDate = tooltip.querySelector("[data-previous-date]");
    const currentValue = tooltip.querySelector("[data-current-value]");
    const previousValue = tooltip.querySelector("[data-previous-value]");
    const announcement = document.querySelector("[data-analytics-announcement]");
    const theme = getComputedStyle(plot);
    const colors = {
        current: theme.getPropertyValue("--analytics-accent").trim(),
        previous: theme.getPropertyValue("--analytics-previous").trim(),
        grid: theme.getPropertyValue("--analytics-grid").trim(),
        label: theme.getPropertyValue("--analytics-muted").trim(),
        paper: theme.getPropertyValue("--analytics-card").trim()
    };
    const whole = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 0 });
    const compact = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 1 });
    const tickCount = 4;
    let mode = "revenue";
    let current = [];
    let previous = [];
    let showData = false;
    let selected = null;
    let geometry;

    function shortDate(value) {
        return value.slice(8, 10) + "/" + value.slice(5, 7);
    }

    function labelFor(value) {
        return whole.format(value) + (mode === "revenue" ? " ₫" : " đơn");
    }

    function tickLabel(value) {
        if (mode === "orders" || value < 1000) return whole.format(value);
        if (value >= 1e9) return compact.format(value / 1e9) + " tỷ";
        if (value >= 1e6) return compact.format(value / 1e6) + " tr";
        return compact.format(value / 1000) + " nghìn";
    }

    function tickStep() {
        const max = Math.max(0, ...current, ...previous);
        if (max === 0) return mode === "revenue" ? 250000 : 1;
        const target = max / tickCount;
        const unit = 10 ** Math.floor(Math.log10(target));
        const step = [1, 2, 2.5, 5, 10].find(value => value * unit >= target) * unit;
        return Math.max(1, Math.ceil(step));
    }

    function xAt(index) {
        return geometry.left + index / (days.length - 1) * (geometry.right - geometry.left);
    }

    function yAt(value) {
        return geometry.bottom - value / geometry.maximum * (geometry.bottom - geometry.top);
    }

    function trace(values) {
        context.beginPath();
        values.forEach((value, index) => {
            if (index === 0) context.moveTo(xAt(index), yAt(value));
            else context.lineTo(xAt(index), yAt(value));
        });
    }

    function drawAxes(step, width, height) {
        context.font = '11px "Be Vietnam Pro", sans-serif';
        context.lineWidth = 1;
        for (let i = 0; i <= tickCount; i++) {
            const value = i * step;
            const y = yAt(value);
            context.beginPath();
            context.strokeStyle = colors.grid;
            if (i > 0) context.setLineDash([3, 4]);
            context.moveTo(geometry.left, y);
            context.lineTo(geometry.right, y);
            context.stroke();
            context.setLineDash([]);
            context.fillStyle = colors.label;
            context.textAlign = "right";
            context.textBaseline = "middle";
            context.fillText(tickLabel(value), geometry.left - 8, y);
        }

        const positions = width < 420 ? 4 : width < 650 ? 5 : 7;
        context.textBaseline = "top";
        for (let tick = 0; tick < positions; tick++) {
            const index = Math.round(tick * (days.length - 1) / (positions - 1));
            context.textAlign = tick === 0 ? "left" : tick === positions - 1 ? "right" : "center";
            context.fillText(shortDate(days[index].date), xAt(index), height - 20);
        }
    }

    function drawTrend() {
        if (!showData) return;
        trace(current);
        context.lineTo(geometry.right, geometry.bottom);
        context.lineTo(geometry.left, geometry.bottom);
        context.closePath();
        const fill = context.createLinearGradient(0, geometry.top, 0, geometry.bottom);
        fill.addColorStop(0, "rgba(190, 120, 78, .23)");
        fill.addColorStop(1, "rgba(190, 120, 78, .025)");
        context.fillStyle = fill;
        context.fill();

        context.lineJoin = "round";
        context.lineCap = "round";
        trace(previous);
        context.strokeStyle = colors.previous;
        context.lineWidth = 1.6;
        context.setLineDash([4, 5]);
        context.stroke();
        context.setLineDash([]);

        trace(current);
        context.strokeStyle = colors.current;
        context.lineWidth = 2.5;
        context.stroke();
        if (days.length <= 7) {
            context.fillStyle = colors.current;
            for (let index = 0; index < days.length; index++) {
                context.beginPath();
                context.arc(xAt(index), yAt(current[index]), 2.6, 0, 2 * Math.PI);
                context.fill();
            }
        }
    }

    function drawSelection() {
        if (selected === null) return;
        const x = xAt(selected);
        context.strokeStyle = colors.previous;
        context.lineWidth = 1;
        context.beginPath();
        context.moveTo(x, geometry.top);
        context.lineTo(x, geometry.bottom);
        context.setLineDash([3, 3]);
        context.stroke();
        context.setLineDash([]);

        context.beginPath();
        context.arc(x, yAt(current[selected]), 4.5, 0, 2 * Math.PI);
        context.fillStyle = colors.paper;
        context.fill();
        context.strokeStyle = colors.current;
        context.lineWidth = 2.2;
        context.stroke();
    }

    function render() {
        const width = frame.clientWidth;
        const height = frame.clientHeight;
        if (!width || !height) return;

        const density = Math.min(window.devicePixelRatio || 1, 2.5);
        canvas.width = Math.round(width * density);
        canvas.height = Math.round(height * density);
        context.setTransform(density, 0, 0, density, 0, 0);
        const step = tickStep();
        const maximum = step * tickCount;
        context.font = '11px "Be Vietnam Pro", sans-serif';
        const labelWidth = Math.max(...Array.from({ length: tickCount + 1 }, (_, i) =>
            context.measureText(tickLabel(i * step)).width));
        geometry = { left: Math.ceil(labelWidth) + 13, right: width - 7, top: 13, bottom: height - 30, maximum };
        drawAxes(step, width, height);
        drawTrend();
        drawSelection();

        if (selected !== null && !tooltip.hidden) {
            const x = xAt(selected);
            const maxLeft = Math.max(0, width - tooltip.offsetWidth);
            const preferRight = x + 12 + tooltip.offsetWidth <= width;
            const left = preferRight ? x + 12 : x - tooltip.offsetWidth - 12;
            tooltip.style.left = Math.max(0, Math.min(left, maxLeft)) + "px";
            tooltip.style.top = Math.max(0, geometry.top - 5) + "px";
        }
    }

    function setMode(next) {
        mode = next;
        current = days.map(day => mode === "revenue" ? day.revenue : day.orders);
        previous = days.map(day => mode === "revenue" ? day.previousRevenue : day.previousOrders);
        showData = current.some(value => value > 0) || previous.some(value => value > 0);
        switches.forEach(button => button.setAttribute("aria-pressed", String(button.dataset.analyticsMode === mode)));
        frame.setAttribute("aria-label", mode === "revenue" ? "Biểu đồ doanh thu theo ngày" : "Biểu đồ số đơn theo ngày");
        frame.tabIndex = showData ? 0 : -1;
        empty.textContent = mode === "revenue" ? "Chưa có doanh thu ở hai kỳ so sánh." : "Chưa có đơn hàng ở hai kỳ so sánh.";
        empty.hidden = showData;
        selected = null;
        tooltip.hidden = true;
        announcement.textContent = "";
        render();
    }

    function select(index, announce = false) {
        if (!showData) return;
        const bounded = Math.max(0, Math.min(days.length - 1, index));
        if (selected === bounded && !announce) return;
        selected = bounded;
        const day = days[selected];
        currentDate.textContent = "Kỳ này · " + shortDate(day.date);
        previousDate.textContent = "Kỳ trước · " + shortDate(day.previousDate);
        currentValue.textContent = labelFor(current[selected]);
        previousValue.textContent = labelFor(previous[selected]);
        tooltip.hidden = false;
        if (announce) {
            announcement.textContent = currentDate.textContent + ", " + currentValue.textContent + ". "
                + previousDate.textContent + ", " + previousValue.textContent;
        }
        render();
    }

    function selectAtPointer(event) {
        if (!geometry) return;
        const x = event.clientX - frame.getBoundingClientRect().left;
        select(Math.round((x - geometry.left) / (geometry.right - geometry.left) * (days.length - 1)));
    }

    function clearSelection() {
        selected = null;
        tooltip.hidden = true;
        render();
    }

    plot.hidden = false;
    control.hidden = false;
    setMode(mode);
    switches.forEach(button => button.addEventListener("click", () => setMode(button.dataset.analyticsMode)));
    frame.addEventListener("pointermove", event => {
        if (event.pointerType !== "touch") selectAtPointer(event);
    });
    frame.addEventListener("pointerdown", selectAtPointer);
    frame.addEventListener("pointerleave", event => {
        if (event.pointerType !== "touch" && document.activeElement !== frame) clearSelection();
    });
    frame.addEventListener("focus", () => select(selected ?? days.length - 1, true));
    frame.addEventListener("blur", clearSelection);
    frame.addEventListener("keydown", event => {
        const index = selected ?? days.length - 1;
        switch (event.key) {
            case "ArrowLeft": select(index - 1, true); break;
            case "ArrowRight": select(index + 1, true); break;
            case "Home": select(0, true); break;
            case "End": select(days.length - 1, true); break;
            case "Escape": clearSelection(); break;
            default: return;
        }
        event.preventDefault();
    });
    new ResizeObserver(render).observe(frame);
    document.fonts?.ready.then(render);
})();
