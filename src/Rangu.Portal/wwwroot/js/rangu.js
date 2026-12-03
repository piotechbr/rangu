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
