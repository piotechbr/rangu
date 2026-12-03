// Leitor de QR code pela câmera do celular/tablet do restaurante.
// Usa o leitor nativo do navegador (BarcodeDetector) quando existe; senão, a biblioteca jsQR.

let estado = null;

const IGNORAR_REPETIDO_MS = 3 * 60 * 1000; // o mesmo QR lido de novo logo depois não gera um "já usou hoje" falso
const PAUSA_APOS_LEITURA_MS = 2500;

export async function iniciar(video, dotnet) {
    parar();
    if (!window.isSecureContext || !navigator.mediaDevices?.getUserMedia)
        throw new Error("sem-https");

    const stream = await navigator.mediaDevices.getUserMedia({
        video: { facingMode: { ideal: "environment" }, width: { ideal: 1280 } },
        audio: false,
    });
    video.setAttribute("playsinline", "");
    video.muted = true;
    video.srcObject = stream;
    await video.play();

    let detector = null;
    if ("BarcodeDetector" in window) {
        try {
            const formatos = await BarcodeDetector.getSupportedFormats();
            if (formatos.includes("qr_code")) detector = new BarcodeDetector({ formats: ["qr_code"] });
        } catch { /* usa jsQR */ }
    }

    const canvas = document.createElement("canvas");
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    estado = { stream, ativo: true, pausadoAte: 0, vistos: new Map(), timer: 0 };
    const meu = estado;

    const ler = async () => {
        if (detector) {
            const r = await detector.detect(video);
            return r[0]?.rawValue ?? null;
        }
        const escala = Math.min(1, 640 / Math.max(video.videoWidth, video.videoHeight));
        canvas.width = Math.round(video.videoWidth * escala);
        canvas.height = Math.round(video.videoHeight * escala);
        ctx.drawImage(video, 0, 0, canvas.width, canvas.height);
        const img = ctx.getImageData(0, 0, canvas.width, canvas.height);
        return window.jsQR?.(img.data, img.width, img.height, { inversionAttempts: "dontInvert" })?.data ?? null;
    };

    const ciclo = async () => {
        if (!meu.ativo) return;
        try {
            const agora = Date.now();
            if (agora >= meu.pausadoAte && video.readyState >= 2 && video.videoWidth > 0) {
                const texto = await ler();
                if (texto) {
                    for (const [t, quando] of meu.vistos) if (agora - quando > IGNORAR_REPETIDO_MS) meu.vistos.delete(t);
                    if (!meu.vistos.has(texto)) {
                        meu.vistos.set(texto, agora);
                        meu.pausadoAte = agora + PAUSA_APOS_LEITURA_MS;
                        navigator.vibrate?.(80);
                        await dotnet.invokeMethodAsync("QrLido", texto);
                    }
                }
            }
        } catch (e) {
            console.warn("leitor-qr", e);
        }
        if (meu.ativo) meu.timer = setTimeout(ciclo, 150);
    };
    ciclo();
}

export function parar() {
    if (!estado) return;
    estado.ativo = false;
    clearTimeout(estado.timer);
    estado.stream.getTracks().forEach(t => t.stop());
    estado = null;
}

// Depois de cada leitura, volta o leitor ao topo para o resultado ficar à vista.
export function mostrarResultado() {
    document.querySelector(".leitor")?.scrollTo({ top: 0, behavior: "smooth" });
}
