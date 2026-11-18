// BobTag tag editor page behaviour.
(function () {
    'use strict';

    // Largest side of a replacement image, in pixels. Non-square images get black bars to make them square.
    const MAX_IMAGE_SIZE = 600;
    const JPEG_QUALITY = 0.9;

    // ---- Load page ---------------------------------------------------------------------------

    const uploadForm = document.getElementById('upload-form');
    if (uploadForm) {
        uploadForm.addEventListener('submit', function () {
            document.getElementById('upload-button').disabled = true;
            document.getElementById('upload-status').hidden = false;
        });
    }

    const tagForm = document.getElementById('tag-form');
    if (!tagForm) return;

    const token = tagForm.querySelector('input[name="__RequestVerificationToken"]').value;
    const albumSlot = document.querySelector('.album-art');

    function setSlotImage(slot, url, imageRef) {
        const img = slot.querySelector('.image-button img');
        img.src = url;
        img.hidden = false;
        slot.querySelector('.image-button .slot-placeholder').hidden = true;
        slot.querySelector('input.image-ref').value = imageRef;
    }

    // ---- Apply to all tracks -----------------------------------------------------------------

    const applyAll = document.getElementById('apply-all');
    let applyTimer;
    applyAll.addEventListener('click', function () {
        const artist = document.getElementById('album-artist').value;
        const album = document.getElementById('album-name').value;
        document.querySelectorAll('.track-artist').forEach(i => i.value = artist);
        document.querySelectorAll('.track-album').forEach(i => i.value = album);

        const albumRef = document.getElementById('album-image-ref').value;
        if (albumRef) {
            const albumUrl = albumSlot.querySelector('img').src;
            document.querySelectorAll('.thumb-cell').forEach(slot => setSlotImage(slot, albumUrl, albumRef));
        }

        const status = document.getElementById('apply-status');
        status.textContent = 'Applied to all tracks';
        clearTimeout(applyTimer);
        applyTimer = setTimeout(() => status.textContent = '', 2500);
    });

    // ---- Change image dialog -----------------------------------------------------------------

    const dialogEl = document.getElementById('image-dialog');
    const dialog = bootstrap.Modal.getOrCreateInstance(dialogEl);
    const title = document.getElementById('image-dialog-title');
    const currentImg = document.getElementById('dlg-current');
    const currentNone = document.getElementById('dlg-current-none');
    const preview = document.getElementById('dlg-preview');
    const previewNone = document.getElementById('dlg-preview-none');
    const fileInput = document.getElementById('dlg-file');
    const dropZone = document.getElementById('dlg-drop');
    const info = document.getElementById('dlg-info');
    const error = document.getElementById('dlg-error');
    const okButton = document.getElementById('dlg-ok');

    let activeSlot = null;
    let processedImage = null;
    let loadVersion = 0;

    document.querySelectorAll('.image-button').forEach(button => {
        button.addEventListener('click', () => openDialog(button));
    });

    function openDialog(button) {
        activeSlot = button.closest('.image-slot');
        processedImage = null;
        loadVersion++;

        const label = button.dataset.imageLabel;
        title.textContent = 'Change ' + label.charAt(0).toLowerCase() + label.slice(1);
        const img = button.querySelector('img');
        currentImg.hidden = img.hidden;
        currentNone.hidden = !img.hidden;
        if (!img.hidden) currentImg.src = img.src;

        preview.hidden = true;
        previewNone.hidden = false;
        fileInput.value = '';
        info.textContent = '';
        error.textContent = '';
        okButton.disabled = true;
        okButton.textContent = 'Use this image';

        dialog.show();
    }

    fileInput.addEventListener('change', () => loadFile(fileInput.files[0]));

    dropZone.addEventListener('dragover', e => {
        e.preventDefault();
        dropZone.classList.add('drag-over');
    });
    dropZone.addEventListener('dragleave', () => dropZone.classList.remove('drag-over'));
    dropZone.addEventListener('drop', e => {
        e.preventDefault();
        dropZone.classList.remove('drag-over');
        loadFile(e.dataTransfer.files[0]);
    });

    async function loadFile(file) {
        const version = ++loadVersion;
        error.textContent = '';
        info.textContent = '';
        processedImage = null;
        okButton.disabled = true;

        if (!file) return;
        if (!file.type.startsWith('image/')) {
            error.textContent = 'Please choose an image file (for example JPEG or PNG).';
            return;
        }

        let bitmap;
        try {
            bitmap = await createImageBitmap(file);
        } catch {
            error.textContent = 'That image could not be read. Try a JPEG or PNG file.';
            return;
        }
        if (version !== loadVersion) { bitmap.close(); return; }

        // Shrink so the longest side is at most MAX_IMAGE_SIZE (never enlarge), then centre on a black square.
        const scale = Math.min(1, MAX_IMAGE_SIZE / Math.max(bitmap.width, bitmap.height));
        const width = Math.round(bitmap.width * scale);
        const height = Math.round(bitmap.height * scale);
        const size = Math.max(width, height);

        preview.width = size;
        preview.height = size;
        const ctx = preview.getContext('2d');
        ctx.fillStyle = '#000';
        ctx.fillRect(0, 0, size, size);
        ctx.imageSmoothingQuality = 'high';
        ctx.drawImage(bitmap, Math.floor((size - width) / 2), Math.floor((size - height) / 2), width, height);

        const original = `${bitmap.width} × ${bitmap.height}`;
        bitmap.close();

        const blob = await new Promise(resolve => preview.toBlob(resolve, 'image/jpeg', JPEG_QUALITY));
        if (version !== loadVersion) return;
        if (!blob) {
            error.textContent = 'That image could not be converted.';
            return;
        }

        processedImage = blob;
        preview.hidden = false;
        previewNone.hidden = true;
        info.textContent = `${original} → ${size} × ${size}` + (width !== height ? ' (black bars added to make it square)' : '');
        okButton.disabled = false;
    }

    okButton.addEventListener('click', async () => {
        if (!processedImage || !activeSlot) return;

        okButton.disabled = true;
        okButton.textContent = 'Uploading…';
        error.textContent = '';

        const body = new FormData();
        body.append('image', processedImage, 'image.jpg');

        try {
            const response = await fetch(tagForm.dataset.uploadImageUrl, {
                method: 'POST',
                body: body,
                headers: { 'RequestVerificationToken': token },
            });
            if (!response.ok) {
                throw new Error((await response.text()) || 'The image could not be uploaded.');
            }
            const result = await response.json();
            setSlotImage(activeSlot, result.url, result.imageRef);
            dialog.hide();
        } catch (e) {
            error.textContent = e.message || 'The image could not be uploaded.';
            okButton.disabled = false;
            okButton.textContent = 'Use this image';
        }
    });
})();
