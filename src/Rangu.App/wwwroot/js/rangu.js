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
};
