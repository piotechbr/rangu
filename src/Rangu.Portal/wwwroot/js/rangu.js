// Funções do navegador usadas pelo portal.
window.rangu = {
    // Baixa um arquivo gerado no servidor (planilhas, modelos).
    baixar: async (nome, streamRef) => {
        const buffer = await streamRef.arrayBuffer();
        const url = URL.createObjectURL(new Blob([buffer]));
        const a = document.createElement("a");
        a.href = url;
        a.download = nome ?? "arquivo";
        a.click();
        a.remove();
        URL.revokeObjectURL(url);
    },
    imprimir: () => window.print(),
};

// Spinner nos botões: ao clicar, se a tela demora a responder, o botão gira até ela mudar.
// Enquanto o botão estiver desativado (processando), continua girando.
(() => {
    let botao = null, mostrar = null, limite = null, observador = null;
    const parar = () => {
        clearTimeout(mostrar); clearTimeout(limite); observador?.disconnect();
        if (botao) { botao.classList.remove("girando"); botao.removeAttribute("aria-busy"); }
        botao = null;
    };
    document.addEventListener("click", e => {
        const b = e.target.closest("button, a.btn");
        if (!b || b.disabled || b.closest(".sem-spinner")) return;
        parar();
        botao = b;
        mostrar = setTimeout(() => { if (botao) { botao.classList.add("girando"); botao.setAttribute("aria-busy", "true"); } }, 150);
        limite = setTimeout(parar, 20000);
        observador = new MutationObserver(mudancas => {
            if (!botao) return;
            if (!botao.isConnected) { parar(); return; }
            const fora = mudancas.some(m => !botao.contains(m.target));
            if (fora && !botao.disabled) parar();
        });
        observador.observe(document.body, { subtree: true, childList: true, attributes: true, characterData: true });
        // Se o botão voltar a ficar ativo depois de processar, para também.
        new MutationObserver((m, o) => { if (botao === b && !b.disabled && b.dataset.estavaDesativado) { o.disconnect(); parar(); } if (b.disabled) b.dataset.estavaDesativado = "1"; })
            .observe(b, { attributes: true, attributeFilter: ["disabled"] });
        delete b.dataset.estavaDesativado;
    }, true);
})();
