// Funções pequenas do navegador usadas pelo app do colaborador.
window.rangu = {
    ler: chave => localStorage.getItem(chave),
    gravar: (chave, valor) => localStorage.setItem(chave, valor),
    apagar: chave => localStorage.removeItem(chave),

    // Mantém a tela acesa enquanto o QR está aberto (o caixa precisa ler).
    _trava: null,
    manterTelaAcesa: async () => {
        try { window.rangu._trava = await navigator.wakeLock?.request("screen"); } catch { }
    },
    liberarTela: async () => {
        try { await window.rangu._trava?.release(); } catch { }
        window.rangu._trava = null;
    },

    rolarAte: id => document.getElementById(id)?.scrollIntoView({ behavior: "smooth", block: "start" }),

    // Comemoração rápida quando o pedido é confirmado (respeita quem pede menos movimento).
    confete: () => {
        if (matchMedia("(prefers-reduced-motion: reduce)").matches) return;
        const cores = ["#c2410c", "#f97316", "#facc15", "#16a34a", "#ec4899", "#3b82f6"];
        const caixa = document.createElement("div");
        caixa.className = "confete";
        caixa.setAttribute("aria-hidden", "true");
        for (let i = 0; i < 70; i++) {
            const c = document.createElement("i");
            c.style.left = Math.random() * 100 + "vw";
            c.style.background = cores[i % cores.length];
            c.style.setProperty("--x", (Math.random() * 160 - 80) + "px");
            c.style.setProperty("--r", (Math.random() * 720 - 360) + "deg");
            c.style.animationDelay = Math.random() * .35 + "s";
            c.style.animationDuration = 1.6 + Math.random() * 1.1 + "s";
            if (i % 3 === 0) c.style.borderRadius = "50%";
            caixa.appendChild(c);
        }
        document.body.appendChild(caixa);
        setTimeout(() => caixa.remove(), 3400);
    },
};

// Spinner nos botões: ao tocar, se o app for ao servidor, o botão gira até a resposta chegar.
(() => {
    let pendentes = 0, botao = null, desde = 0, timer = null;
    const original = window.fetch;
    const atualizar = () => {
        if (!botao) return;
        if (pendentes > 0) { botao.classList.add("girando"); botao.setAttribute("aria-busy", "true"); return; }
        botao.classList.remove("girando"); botao.removeAttribute("aria-busy"); botao = null;
    };
    window.fetch = async (...args) => {
        pendentes++;
        // Só conta como "do botão" a chamada que começa logo depois do toque.
        if (botao && Date.now() - desde < 400) { clearTimeout(timer); timer = setTimeout(atualizar, 150); }
        try { return await original(...args); }
        finally { pendentes--; if (pendentes === 0) setTimeout(atualizar, 0); }
    };
    document.addEventListener("click", e => {
        const b = e.target.closest("button, a.btn");
        if (!b || b.disabled) return;
        if (botao && botao !== b) { botao.classList.remove("girando"); botao.removeAttribute("aria-busy"); }
        botao = b; desde = Date.now();
    }, true);
})();

// Ação que demora (passou de 0,6 s depois de um toque): mostra o prato com os talheres girando, como no portal.
(() => {
    let pendentes = 0, timer = null, aviso = null, toque = 0;
    const original = window.fetch;
    const mostrar = () => {
        if (pendentes === 0 || aviso || document.querySelector("p.carregando[role=status]")) return;
        aviso = document.createElement("p");
        aviso.className = "carregando";
        aviso.setAttribute("role", "status");
        aviso.textContent = "Carregando…";
        document.body.appendChild(aviso);
    };
    const esconder = () => { clearTimeout(timer); timer = null; aviso?.remove(); aviso = null; };
    document.addEventListener("click", () => { toque = Date.now(); }, true);
    window.fetch = async (...args) => {
        const doToque = Date.now() - toque < 400;
        if (doToque) { pendentes++; if (!timer) timer = setTimeout(mostrar, 600); }
        try { return await original(...args); }
        finally { if (doToque && --pendentes === 0) esconder(); }
    };
})();
