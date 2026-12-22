// Saves bytes from .NET as a file download (the account data export). Imported on demand by
// AccountDeletionComponent; the bytes arrive base64-encoded.
export function downloadFile(fileName, contentType, base64) {
    const binary = atob(base64);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) {
        bytes[i] = binary.charCodeAt(i);
    }
    const url = URL.createObjectURL(new Blob([bytes], { type: contentType || 'application/json' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName || 'account-export.json';
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}
