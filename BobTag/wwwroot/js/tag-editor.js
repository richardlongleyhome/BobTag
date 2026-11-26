// BobTag tag editor page behaviour.
(function () {
    'use strict';

    // Largest side of a replacement image, in pixels. Non-square images get black bars to make them square.
    const MAX_IMAGE_SIZE = 600;
    const JPEG_QUALITY = 0.9;

    // A file whose length differs from the release's track length by more than this gets a warning.
    const LENGTH_TOLERANCE_MS = 10000;

    // ---- Load page ---------------------------------------------------------------------------

    // The buttons ask the server to show a Windows file/folder dialog, so BobTag knows where the files are.
    const loadForm = document.getElementById('load-form');
    if (loadForm) {
        const loadToken = loadForm.querySelector('input[name="__RequestVerificationToken"]').value;
        const chooseFiles = document.getElementById('choose-files');
        const chooseFolder = document.getElementById('choose-folder');
        const loadStatus = document.getElementById('load-status');

        function setLoadStatus(text, isError) {
            loadStatus.textContent = text;
            loadStatus.className = 'form-text' + (isError ? ' text-danger' : '');
        }

        async function choose(url) {
            chooseFiles.disabled = true;
            chooseFolder.disabled = true;
            setLoadStatus('Waiting for you to choose…');
            try {
                const response = await fetch(url, { method: 'POST', headers: { 'RequestVerificationToken': loadToken } });
                if (!response.ok) throw new Error('Something went wrong opening the files. Please try again.');
                const result = await response.json();
                if (result.url) {
                    setLoadStatus('Loading…');
                    window.location.href = result.url;
                    return;
                }
                setLoadStatus(result.error || '', Boolean(result.error));
            } catch (e) {
                setLoadStatus(e.message, true);
            }
            chooseFiles.disabled = false;
            chooseFolder.disabled = false;
        }

        // Coming back with the browser's Back button can restore the page mid-load; reset it.
        window.addEventListener('pageshow', () => {
            chooseFiles.disabled = false;
            chooseFolder.disabled = false;
            setLoadStatus('');
        });

        chooseFiles.addEventListener('click', () => choose(loadForm.dataset.chooseFilesUrl));
        chooseFolder.addEventListener('click', () => choose(loadForm.dataset.chooseFolderUrl));
    }

    const tagForm = document.getElementById('tag-form');
    if (!tagForm) return;

    const token = tagForm.querySelector('input[name="__RequestVerificationToken"]').value;

    // ---- New Album ---------------------------------------------------------------------------

    // Remember every field's starting value, so New Album only asks for confirmation if something was changed.
    const editableFields = Array.from(tagForm.querySelectorAll('input[name]'))
        .filter(input => input.name !== '__RequestVerificationToken');
    const initialValues = new Map(editableFields.map(input => [input, input.value]));

    const newAlbum = document.getElementById('new-album');
    if (newAlbum) {
        newAlbum.addEventListener('click', e => {
            const changed = editableFields.some(input => input.value !== initialValues.get(input));
            if (changed && !confirm('Start a new album?\n\nThe changes you have made to this one will be lost.')) {
                e.preventDefault();
            }
        });
    }
    const albumSlot = document.querySelector('.album-art');
    const albumArtistInput = document.getElementById('album-artist');
    const albumNameInput = document.getElementById('album-name');
    const trackRows = Array.from(document.querySelectorAll('.track-row'));

    // ---- Shared helpers ----------------------------------------------------------------------

    function setSlotImage(slot, url, imageRef) {
        const img = slot.querySelector('.image-button img');
        img.src = url;
        img.hidden = false;
        slot.querySelector('.image-button .slot-placeholder').hidden = true;
        slot.querySelector('input.image-ref').value = imageRef;
    }

    /**
     * Draws an image onto a canvas, shrunk so its longest side is at most MAX_IMAGE_SIZE (never enlarged)
     * and centred on a black square. Returns the JPEG blob and a description of the change.
     */
    async function squareImage(bitmap, canvas) {
        const scale = Math.min(1, MAX_IMAGE_SIZE / Math.max(bitmap.width, bitmap.height));
        const width = Math.round(bitmap.width * scale);
        const height = Math.round(bitmap.height * scale);
        const size = Math.max(width, height);

        canvas.width = size;
        canvas.height = size;
        const ctx = canvas.getContext('2d');
        ctx.fillStyle = '#000';
        ctx.fillRect(0, 0, size, size);
        ctx.imageSmoothingQuality = 'high';
        ctx.drawImage(bitmap, Math.floor((size - width) / 2), Math.floor((size - height) / 2), width, height);

        const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg', JPEG_QUALITY));
        const info = `${bitmap.width} × ${bitmap.height} → ${size} × ${size}` +
            (width !== height ? ' (black bars added to make it square)' : '');
        return { blob, info };
    }

    /** Uploads a processed JPEG; returns { imageRef, url }. */
    async function uploadImage(blob) {
        const body = new FormData();
        body.append('image', blob, 'image.jpg');
        const response = await fetch(tagForm.dataset.uploadImageUrl, {
            method: 'POST',
            body: body,
            headers: { 'RequestVerificationToken': token },
        });
        if (!response.ok) {
            throw new Error((await response.text()) || 'The image could not be uploaded.');
        }
        return response.json();
    }

    async function getJson(baseUrl, params) {
        const url = new URL(baseUrl, window.location.origin);
        Object.entries(params).forEach(([k, v]) => { if (v !== null && v !== undefined) url.searchParams.set(k, v); });
        const response = await fetch(url);
        if (!response.ok) {
            throw new Error((await response.text()) || 'Something went wrong. Please try again.');
        }
        return response.json();
    }

    function formatLength(ms) {
        const seconds = Math.round(ms / 1000);
        return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
    }

    /** Removes only the characters Windows doesn't allow in filenames; all other scripts are kept. */
    function safeFileName(text) {
        return text
            .replace(/[\\/:*?"<>|\u0000-\u001f]/g, '')
            .replace(/\s+/g, ' ')
            .trim()
            .replace(/[. ]+$/, '');
    }

    // ---- Apply to all tracks -----------------------------------------------------------------

    const applyAll = document.getElementById('apply-all');
    let applyTimer;
    applyAll.addEventListener('click', function () {
        const artist = albumArtistInput.value;
        const album = albumNameInput.value;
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

    // ---- Match Filenames to Track Names ------------------------------------------------------

    const matchFilenames = document.getElementById('match-filenames');
    const filenamesBeforeMatch = new Map();

    /** "01 - Let's Go.mp3"; just "Let's Go.mp3" without a track number; null (leave as is) without a title. */
    function matchedFileName(row, width) {
        const title = safeFileName(row.querySelector('.track-title').value);
        if (!title) return null;
        const number = parseInt(row.querySelector('.track-number').value, 10);
        const prefix = number > 0 ? `${String(number).padStart(width, '0')} - ` : '';
        return `${prefix}${title}.mp3`;
    }

    /** When the box is ticked, regenerates every filename from its row's track number and title. */
    function applyMatchedFilenames() {
        if (!matchFilenames.checked) return;
        const numbers = trackRows.map(r => parseInt(r.querySelector('.track-number').value, 10)).filter(n => n > 0);
        const width = Math.max(2, String(Math.max(trackRows.length, ...numbers)).length);
        trackRows.forEach(row => {
            const name = matchedFileName(row, width);
            if (name) row.querySelector('.track-filename').value = name;
        });
    }

    matchFilenames.addEventListener('change', () => {
        trackRows.forEach(row => {
            const input = row.querySelector('.track-filename');
            if (matchFilenames.checked) {
                filenamesBeforeMatch.set(input, input.value);
                input.readOnly = true;
            } else {
                // Unticking puts back the filenames as they were before ticking.
                input.readOnly = false;
                if (filenamesBeforeMatch.has(input)) input.value = filenamesBeforeMatch.get(input);
            }
        });
        if (!matchFilenames.checked) filenamesBeforeMatch.clear();
        applyMatchedFilenames();
    });

    // Keep filenames in step while titles or track numbers are typed.
    tagForm.addEventListener('input', e => {
        if (e.target.matches('.track-title, .track-number')) applyMatchedFilenames();
    });

    // ---- Change image dialog -----------------------------------------------------------------

    const imageDialog = bootstrap.Modal.getOrCreateInstance(document.getElementById('image-dialog'));
    const imageTitle = document.getElementById('image-dialog-title');
    const currentImg = document.getElementById('dlg-current');
    const currentNone = document.getElementById('dlg-current-none');
    const preview = document.getElementById('dlg-preview');
    const previewNone = document.getElementById('dlg-preview-none');
    const fileInput = document.getElementById('dlg-file');
    const dropZone = document.getElementById('dlg-drop');
    const imageInfo = document.getElementById('dlg-info');
    const imageError = document.getElementById('dlg-error');
    const okButton = document.getElementById('dlg-ok');

    let activeSlot = null;
    let processedImage = null;
    let loadVersion = 0;

    document.querySelectorAll('.image-button').forEach(button => {
        button.addEventListener('click', () => openImageDialog(button));
    });

    function openImageDialog(button) {
        activeSlot = button.closest('.image-slot');
        processedImage = null;
        loadVersion++;

        const label = button.dataset.imageLabel;
        imageTitle.textContent = 'Change ' + label.charAt(0).toLowerCase() + label.slice(1);
        const img = button.querySelector('img');
        currentImg.hidden = img.hidden;
        currentNone.hidden = !img.hidden;
        if (!img.hidden) currentImg.src = img.src;

        preview.hidden = true;
        previewNone.hidden = false;
        fileInput.value = '';
        imageInfo.textContent = '';
        imageError.textContent = '';
        okButton.disabled = true;
        okButton.textContent = 'Use this image';

        imageDialog.show();
    }

    fileInput.addEventListener('change', () => loadImageFile(fileInput.files[0]));

    dropZone.addEventListener('dragover', e => {
        e.preventDefault();
        dropZone.classList.add('drag-over');
    });
    dropZone.addEventListener('dragleave', () => dropZone.classList.remove('drag-over'));
    dropZone.addEventListener('drop', e => {
        e.preventDefault();
        dropZone.classList.remove('drag-over');
        loadImageFile(e.dataTransfer.files[0]);
    });

    async function loadImageFile(file) {
        const version = ++loadVersion;
        imageError.textContent = '';
        imageInfo.textContent = '';
        processedImage = null;
        okButton.disabled = true;

        if (!file) return;
        if (!file.type.startsWith('image/')) {
            imageError.textContent = 'Please choose an image file (for example JPEG or PNG).';
            return;
        }

        let bitmap;
        try {
            bitmap = await createImageBitmap(file);
        } catch {
            imageError.textContent = 'That image could not be read. Try a JPEG or PNG file.';
            return;
        }
        if (version !== loadVersion) { bitmap.close(); return; }

        const result = await squareImage(bitmap, preview);
        bitmap.close();
        if (version !== loadVersion) return;
        if (!result.blob) {
            imageError.textContent = 'That image could not be converted.';
            return;
        }

        processedImage = result.blob;
        preview.hidden = false;
        previewNone.hidden = true;
        imageInfo.textContent = result.info;
        okButton.disabled = false;
    }

    okButton.addEventListener('click', async () => {
        if (!processedImage || !activeSlot) return;

        okButton.disabled = true;
        okButton.textContent = 'Uploading…';
        imageError.textContent = '';

        try {
            const result = await uploadImage(processedImage);
            setSlotImage(activeSlot, result.url, result.imageRef);
            imageDialog.hide();
        } catch (e) {
            imageError.textContent = e.message || 'The image could not be uploaded.';
            okButton.disabled = false;
            okButton.textContent = 'Use this image';
        }
    });

    // ---- Online lookup -----------------------------------------------------------------------

    const SCRIPT_NAMES = {
        Jpan: 'Japanese', Kore: 'Korean', Hang: 'Korean', Hani: 'Chinese', Hans: 'Chinese (Simplified)',
        Hant: 'Chinese (Traditional)', Kana: 'Japanese', Hira: 'Japanese', Latn: 'Latin', Cyrl: 'Cyrillic',
        Grek: 'Greek', Arab: 'Arabic', Hebr: 'Hebrew', Thai: 'Thai',
    };

    const lookupCode = document.getElementById('lookup-code');
    const lookupButton = document.getElementById('lookup-button');
    const lookupStatus = document.getElementById('lookup-status');
    const revertButton = document.getElementById('revert-lookup');
    const releaseDialog = bootstrap.Modal.getOrCreateInstance(document.getElementById('release-dialog'));
    const releaseList = document.getElementById('release-list');
    const releaseSummary = document.getElementById('release-summary');

    let snapshot = null;

    function setLookupStatus(text, kind) {
        lookupStatus.textContent = text;
        lookupStatus.className = 'small ' + (kind === 'error' ? 'text-danger' : kind === 'warning' ? 'text-warning-emphasis' : 'text-muted');
    }

    function setBusy(busy) {
        lookupButton.disabled = busy;
        lookupCode.disabled = busy;
        revertButton.disabled = busy;
    }

    lookupCode.addEventListener('keydown', e => {
        if (e.key === 'Enter') {
            e.preventDefault();
            lookup();
        }
    });
    lookupButton.addEventListener('click', lookup);

    async function lookup() {
        const code = lookupCode.value.trim();
        if (!code) {
            setLookupStatus('Enter a catalogue number or barcode.', 'error');
            lookupCode.focus();
            return;
        }

        setBusy(true);
        setLookupStatus('Searching MusicBrainz…');
        try {
            const result = await getJson(tagForm.dataset.lookupUrl, { code });
            if (result.choices.length === 0) {
                setLookupStatus(`No albums were found for “${code}”.`, 'warning');
                return;
            }
            setLookupStatus('');
            showChoices(code, result.choices);
        } catch (e) {
            setLookupStatus(e.message, 'error');
        } finally {
            setBusy(false);
        }
    }

    function showChoices(code, choices) {
        const fileCount = trackRows.length;
        releaseSummary.textContent = choices.length === 1
            ? `One album was found for “${code}”. Is this the right one?`
            : `${choices.length} albums were found for “${code}”. Choose the right one, or “None of these” to cancel.`;

        releaseList.replaceChildren(...choices.map(choice => {
            const item = document.createElement('button');
            item.type = 'button';
            item.className = 'list-group-item list-group-item-action release-choice';

            const thumb = document.createElement('img');
            thumb.className = 'release-thumb';
            thumb.alt = '';
            thumb.loading = 'lazy';
            thumb.src = `https://coverartarchive.org/release/${choice.releaseId}/front-250`;
            thumb.addEventListener('error', () => thumb.replaceWith(Object.assign(document.createElement('span'), {
                className: 'release-thumb release-thumb-none', textContent: '♫',
            })));

            const text = document.createElement('div');
            text.className = 'release-text';

            const heading = document.createElement('div');
            const title = document.createElement('strong');
            title.textContent = choice.title;
            heading.append(title, ` — ${choice.artist}`);

            const details = [
                choice.date, choice.country,
                [choice.label, choice.catalogNumber].filter(Boolean).join(' '),
                choice.format,
                choice.barcode ? `Barcode ${choice.barcode}` : null,
                `${choice.trackCount} track${choice.trackCount === 1 ? '' : 's'}`,
                choice.disc ? `Disc ${choice.disc} of ${choice.discCount}` : null,
            ].filter(Boolean).join(' · ');
            const detailLine = document.createElement('div');
            detailLine.className = 'small text-muted';
            detailLine.textContent = details;

            const notes = [];
            if (choice.script) notes.push(`Track names in ${SCRIPT_NAMES[choice.script] || choice.script} script`);
            if (choice.status === 'Pseudo-Release') notes.push('translated or romanised version');
            else if (choice.status && choice.status !== 'Official') notes.push(choice.status);
            const noteLine = document.createElement('div');
            noteLine.className = 'small text-muted';
            noteLine.textContent = notes.join(' · ');

            text.append(heading, detailLine, noteLine);

            if (choice.trackCount === fileCount) {
                const badge = document.createElement('span');
                badge.className = 'badge text-bg-success release-badge';
                badge.textContent = `Matches your ${fileCount} file${fileCount === 1 ? '' : 's'}`;
                text.append(badge);
            }

            item.append(thumb, text);
            item.addEventListener('click', () => {
                releaseDialog.hide();
                loadRelease(choice);
            });
            return item;
        }));

        releaseDialog.show();
    }

    async function loadRelease(choice) {
        setBusy(true);
        setLookupStatus('Getting the track list…');
        try {
            const release = await getJson(tagForm.dataset.releaseUrl, { id: choice.releaseId, disc: choice.disc });

            snapshot = takeSnapshot();
            fillGrid(release);
            revertButton.hidden = false;

            const messages = [`Filled in from “${release.title}”.`];
            let kind = 'info';
            if (release.tracks.length !== trackRows.length) {
                messages.push(`The album has ${release.tracks.length} tracks but ${trackRows.length} files are loaded.`);
                kind = 'warning';
            }

            // Images are only replaced once new cover art has been fetched and uploaded successfully,
            // so if there is none (or it fails), any existing artwork stays as it was.
            const keptArt = hasAnyArtwork() ? ' The existing artwork has been kept.' : '';
            if (release.hasFrontCover) {
                setLookupStatus('Getting the cover art…');
                try {
                    await applyCoverArt(choice.releaseId);
                } catch {
                    messages.push('The cover art could not be loaded.' + keptArt);
                    kind = 'warning';
                }
            } else {
                messages.push('No cover art is available for it.' + keptArt);
            }

            if (trackRows.some(r => !r.querySelector('.row-warning').hidden)) {
                messages.push('Check the highlighted tracks.');
                kind = 'warning';
            }
            setLookupStatus(messages.join(' '), kind);
        } catch (e) {
            setLookupStatus(e.message, 'error');
        } finally {
            setBusy(false);
        }
    }

    function fillGrid(release) {
        albumArtistInput.value = release.artist;
        albumNameInput.value = release.title;

        const byNumber = new Map(release.tracks.map(t => [t.number, t]));
        const used = new Set();
        const matched = new Map();

        // Match by the track number in each row first, then give rows without a match the remaining tracks in order.
        trackRows.forEach(row => {
            const number = parseInt(row.querySelector('.track-number').value, 10);
            const track = byNumber.get(number);
            if (track && !used.has(track)) {
                matched.set(row, track);
                used.add(track);
            }
        });
        const remaining = release.tracks.filter(t => !used.has(t));
        trackRows.filter(row => !matched.has(row)).forEach(row => {
            const track = remaining.shift();
            if (track) matched.set(row, track);
        });

        const width = Math.max(2, String(release.tracks.length).length);

        trackRows.forEach(row => {
            const warning = row.querySelector('.row-warning');
            const track = matched.get(row);

            row.querySelector('.track-album').value = release.title;

            if (!track) {
                row.querySelector('.track-artist').value = release.artist;
                showRowWarning(row, 'There is no matching track on this album.');
                return;
            }

            row.querySelector('.track-number').value = track.number;
            row.querySelector('.track-title').value = track.title;
            row.querySelector('.track-artist').value = track.artist;

            const name = safeFileName(track.title);
            if (name) {
                row.querySelector('.track-filename').value = `${String(track.number).padStart(width, '0')} - ${name}.mp3`;
            }

            const fileMs = parseInt(row.dataset.durationMs, 10);
            if (track.lengthMs && fileMs && Math.abs(track.lengthMs - fileMs) > LENGTH_TOLERANCE_MS) {
                showRowWarning(row, `Length doesn't match: this file is ${formatLength(fileMs)}, the album track is ${formatLength(track.lengthMs)}.`);
            } else {
                warning.hidden = true;
                row.classList.remove('table-warning');
            }
        });

        applyMatchedFilenames();
    }

    function hasAnyArtwork() {
        return Array.from(document.querySelectorAll('.image-slot .image-button img')).some(img => !img.hidden);
    }

    function showRowWarning(row, text) {
        const warning = row.querySelector('.row-warning');
        warning.textContent = text;
        warning.hidden = false;
        row.classList.add('table-warning');
    }

    async function applyCoverArt(releaseId) {
        const url = new URL(tagForm.dataset.coverArtUrl, window.location.origin);
        url.searchParams.set('id', releaseId);
        const response = await fetch(url);
        if (!response.ok) throw new Error('No cover art');

        const bitmap = await createImageBitmap(await response.blob());
        const { blob } = await squareImage(bitmap, document.createElement('canvas'));
        bitmap.close();
        if (!blob) throw new Error('Could not convert cover art');

        const result = await uploadImage(blob);
        document.querySelectorAll('.image-slot').forEach(slot => setSlotImage(slot, result.url, result.imageRef));
    }

    // ---- Revert lookup -----------------------------------------------------------------------

    function takeSnapshot() {
        return {
            fields: Array.from(tagForm.querySelectorAll('input[name]'))
                .filter(input => input.name !== '__RequestVerificationToken')
                .map(input => ({ input, value: input.value })),
            slots: Array.from(document.querySelectorAll('.image-slot')).map(slot => {
                const img = slot.querySelector('.image-button img');
                return {
                    img,
                    placeholder: slot.querySelector('.slot-placeholder'),
                    src: img.getAttribute('src'),
                    imgHidden: img.hidden,
                    placeholderHidden: slot.querySelector('.slot-placeholder').hidden,
                };
            }),
            warnings: trackRows.map(row => ({
                row,
                text: row.querySelector('.row-warning').textContent,
                hidden: row.querySelector('.row-warning').hidden,
            })),
        };
    }

    revertButton.addEventListener('click', () => {
        if (!snapshot) return;

        snapshot.fields.forEach(f => f.input.value = f.value);
        snapshot.slots.forEach(s => {
            if (s.src === null) s.img.removeAttribute('src'); else s.img.setAttribute('src', s.src);
            s.img.hidden = s.imgHidden;
            s.placeholder.hidden = s.placeholderHidden;
        });
        snapshot.warnings.forEach(w => {
            const warning = w.row.querySelector('.row-warning');
            warning.textContent = w.text;
            warning.hidden = w.hidden;
            w.row.classList.toggle('table-warning', !w.hidden);
        });

        // If filenames are being matched to track names, keep them consistent with the restored titles.
        applyMatchedFilenames();

        snapshot = null;
        revertButton.hidden = true;
        setLookupStatus('Reverted to how it was before the lookup.');
    });

    // ---- Saving ------------------------------------------------------------------------------

    const saveFolder = document.getElementById('save-folder');
    const saveOverwrite = document.getElementById('save-overwrite');
    const saveStatus = document.getElementById('save-status');
    const showInFolder = document.getElementById('show-in-folder');
    const saveDialogEl = document.getElementById('save-dialog');
    const saveDialog = bootstrap.Modal.getOrCreateInstance(saveDialogEl);

    const CANCEL = { label: 'Cancel', value: null, style: 'btn-secondary' };
    const OK = { label: 'OK', value: null, style: 'btn-primary' };

    function setSaveStatus(text, kind) {
        saveStatus.textContent = text;
        saveStatus.className = 'small ' + ({ error: 'text-danger', success: 'text-success', warning: 'text-warning-emphasis' }[kind] || 'text-muted');
    }

    function setSaveBusy(busy) {
        saveFolder.disabled = busy;
        saveOverwrite.disabled = busy;
    }

    function para(text, className) {
        const p = document.createElement('p');
        p.textContent = text;
        if (className) p.className = className;
        return p;
    }

    function bulletList(items) {
        const ul = document.createElement('ul');
        ul.className = 'save-list';
        items.forEach(text => ul.append(Object.assign(document.createElement('li'), { textContent: text })));
        return ul;
    }

    /**
     * Shows the save dialog; resolves with the clicked button's value, or null if it was closed.
     * A button click answers straight away (not after the closing animation, which Bootstrap skips if the dialog
     * is still opening), then waits for the dialog to finish closing so another can be shown afterwards.
     */
    function ask(title, bodyNodes, buttons) {
        return new Promise(resolve => {
            let answered = false;
            let opened = false;
            const hidden = new Promise(done => saveDialogEl.addEventListener('hidden.bs.modal', done, { once: true }));
            // If a button was clicked while the dialog was still opening, close it as soon as it has opened.
            saveDialogEl.addEventListener('shown.bs.modal', () => { opened = true; if (answered) saveDialog.hide(); }, { once: true });
            const answer = value => {
                if (answered) return;
                answered = true;
                if (opened) saveDialog.hide();
                Promise.race([hidden, new Promise(r => setTimeout(r, 600))]).then(() => resolve(value));
            };

            document.getElementById('save-dialog-title').textContent = title;
            document.getElementById('save-dialog-body').replaceChildren(...bodyNodes);
            document.getElementById('save-dialog-buttons').replaceChildren(...buttons.map(b => {
                const button = Object.assign(document.createElement('button'), { type: 'button', className: 'btn ' + b.style, textContent: b.label });
                button.addEventListener('click', () => answer(b.value));
                return button;
            }));
            hidden.then(() => answer(null));
            saveDialog.show();
        });
    }

    async function postForm(baseUrl, params) {
        const url = new URL(baseUrl, window.location.origin);
        Object.entries(params).forEach(([k, v]) => url.searchParams.set(k, v));
        const response = await fetch(url, { method: 'POST', body: new FormData(tagForm), headers: { 'RequestVerificationToken': token } });
        if (!response.ok) throw new Error((await response.text()) || 'Something went wrong. Please try again.');
        return response.json();
    }

    /** Album panel edits that haven't been copied to the tracks with "Apply to all tracks". */
    function unappliedPanelWarnings() {
        const warnings = [];
        const artist = albumArtistInput.value.trim();
        const album = albumNameInput.value.trim();
        const albumRef = document.getElementById('album-image-ref');
        if (albumArtistInput.value !== initialValues.get(albumArtistInput)
            && trackRows.some(r => r.querySelector('.track-artist').value.trim() !== artist)) {
            warnings.push(`The band name "${artist}" in the album panel hasn't been applied to all tracks.`);
        }
        if (albumNameInput.value !== initialValues.get(albumNameInput)
            && trackRows.some(r => r.querySelector('.track-album').value.trim() !== album)) {
            warnings.push(`The album name "${album}" in the album panel hasn't been applied to all tracks.`);
        }
        if (albumRef.value !== initialValues.get(albumRef)
            && trackRows.some(r => r.querySelector('.track-image-ref').value !== albumRef.value)) {
            warnings.push("The new album image hasn't been applied to all tracks.");
        }
        return warnings;
    }

    async function startSave(mode) {
        setSaveBusy(true);
        showInFolder.hidden = true;
        setSaveStatus('Checking…');
        try {
            const plan = await postForm(tagForm.dataset.planSaveUrl, { mode });
            setSaveStatus('');

            if (plan.errors.length > 0) {
                await ask("Can't save yet", [para('Nothing has been saved. Please fix these first:'), bulletList(plan.errors)], [OK]);
                return;
            }

            const warnings = unappliedPanelWarnings();
            const warningNodes = warnings.length === 0 ? [] : [
                para('Before you save:', 'fw-semibold mb-1'),
                bulletList(warnings),
                para('Choose Cancel and use "Apply to all tracks" if you want these on every track.', 'small text-muted'),
            ];

            let folderChoice = 'New';
            if (mode === 'Folder') {
                if (plan.saveFolderExists) {
                    folderChoice = await ask(`The ${plan.saveFolderName} folder already exists`,
                        [para(`There is already a ${plan.saveFolderName} folder in ${plan.folder}.`),
                         para(`Replacing it removes the MP3s already in it (from an earlier save) and saves these tracks there instead.`, 'small'),
                         ...warningNodes],
                        [CANCEL,
                         { label: `Save to ${plan.numberedFolderName}`, value: 'Numbered', style: 'btn-outline-primary' },
                         { label: 'Replace it', value: 'Replace', style: 'btn-primary' }]);
                    if (!folderChoice) return;
                } else if (warnings.length > 0) {
                    if (!await ask('Save to Folder?', warningNodes, [CANCEL, { label: 'Save anyway', value: true, style: 'btn-primary' }])) return;
                }
            } else {
                if (plan.items.length === 0) {
                    await ask('Nothing to save', [para("None of the files have changed, so there's nothing to overwrite."), ...warningNodes], [OK]);
                    return;
                }
                const count = plan.items.length;
                const lines = plan.items.map(i => i.renamed
                    ? `${i.originalName} → ${i.newName}` + (i.tagsChanged ? ' (tags updated and renamed)' : ' (renamed)')
                    : `${i.originalName} (tags updated)`);
                const body = [
                    para(`This will change ${count} original file${count === 1 ? '' : 's'} in ${plan.folder}. It can't be undone.`, 'fw-semibold'),
                    bulletList(lines),
                ];
                if (plan.items.some(i => i.renamed)) {
                    body.push(para('Renamed files are updated and given their new name; the old filenames will no longer exist.', 'small'));
                }
                body.push(para('To keep the original files unchanged, choose Cancel and use Save to Folder instead.', 'small text-muted'), ...warningNodes);
                if (!await ask('Overwrite your original files?', body, [CANCEL, { label: 'Overwrite Files', value: true, style: 'btn-danger' }])) return;
            }

            setSaveStatus(mode === 'Folder' ? 'Saving to the folder…' : 'Saving the files…');
            const result = await postForm(tagForm.dataset.saveUrl, { mode, folderChoice });

            if (result.reload) {
                // The files on disk changed (and maybe their names): reload; the outcome is shown at the top.
                window.location.reload();
                return;
            }
            if (result.success) {
                setSaveStatus(result.message, 'success');
                showInFolder.hidden = mode !== 'Folder';
            } else {
                setSaveStatus(result.message, 'error');
                if (result.failures.length > 0) await ask('Not saved', [para(result.message), bulletList(result.failures)], [OK]);
            }
        } catch (e) {
            setSaveStatus(e.message, 'error');
        } finally {
            setSaveBusy(false);
        }
    }

    saveFolder.addEventListener('click', () => startSave('Folder'));
    saveOverwrite.addEventListener('click', () => startSave('Overwrite'));

    showInFolder.addEventListener('click', () => {
        fetch(tagForm.dataset.showInFolderUrl, { method: 'POST', headers: { 'RequestVerificationToken': token } });
    });
})();
