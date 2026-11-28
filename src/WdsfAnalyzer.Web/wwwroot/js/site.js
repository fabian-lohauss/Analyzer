document.querySelectorAll('[data-analysis-form]').forEach((form) => {
	form.addEventListener('submit', (event) => {
		if (form.dataset.submitting === 'true') {
			event.preventDefault();
			return;
		}

		if (!form.checkValidity()) return;

		form.dataset.submitting = 'true';
		document.querySelector('[data-loading-layer]')?.removeAttribute('hidden');
		document.body.classList.add('is-loading');
		document.querySelectorAll('[data-analysis-form] button').forEach((button) => {
			button.setAttribute('aria-disabled', 'true');
		});
	});
});

const athleteLookup = document.querySelector('[data-athlete-lookup]');
if (athleteLookup && typeof athleteLookup.showModal === 'function') {
	const triggers = document.querySelectorAll('[data-athlete-lookup-open]');
	let trigger;
	let minInput;
	const form = athleteLookup.querySelector('[data-athlete-lookup-form]');
	const status = athleteLookup.querySelector('[data-athlete-lookup-status]');
	const results = athleteLookup.querySelector('[data-athlete-lookup-results]');
	const pages = athleteLookup.querySelector('[data-athlete-lookup-pages]');
	const previous = pages.querySelector('[data-athlete-lookup-previous]');
	const next = pages.querySelector('[data-athlete-lookup-next]');
	const pageLabel = pages.querySelector('[data-athlete-lookup-page]');
	let request;
	let currentPage = 1;
	let currentName = '';

	for (const button of triggers) {
		const input = button.closest('.min-entry')?.querySelector('input');
		if (!input) continue;
		button.hidden = false;
		button.addEventListener('click', () => {
			trigger = button;
			minInput = input;
			athleteLookup.showModal();
		});
	}
	athleteLookup.querySelector('[data-athlete-lookup-close]').addEventListener('click', () => athleteLookup.close());
	athleteLookup.addEventListener('close', () => {
		request?.abort();
		(athleteLookup.returnValue === 'selected' ? minInput : trigger).focus();
		athleteLookup.returnValue = '';
	});

	const search = async (name, page) => {
		request?.abort();
		if (name.length < 2) {
			pages.hidden = true;
			results.replaceChildren();
			status.textContent = 'Enter at least two characters.';
			return;
		}

		const controller = new AbortController();
		request = controller;
		const url = new URL(form.action);
		url.searchParams.set('name', name);
		url.searchParams.set('pageNumber', page);
		status.textContent = 'Searching WDSF…';
		try {
			const response = await fetch(url, { signal: controller.signal });
			if (!response.ok) throw new Error('Athlete lookup failed');
			const { matches, hasMore } = await response.json();
			if (controller.signal.aborted) return;
			currentName = name;
			currentPage = page;
			results.replaceChildren();
			pages.hidden = page === 1 && !hasMore;
			previous.disabled = page === 1;
			next.disabled = !hasMore;
			pageLabel.textContent = `Page ${page}`;
			status.textContent = matches.length
				? 'Choose an athlete to use their MIN.'
				: page > 1 ? 'No more matches. Go back to the previous page.' : 'No active athletes found. Try a surname or a different spelling.';
			for (const match of matches) {
				const item = document.createElement('li');
				const button = document.createElement('button');
				button.type = 'button';
				button.className = 'secondary-button';
				button.textContent = `${match.name} · ${match.country} · MIN ${match.min}`;
				button.addEventListener('click', () => {
					minInput.value = match.min;
					minInput.dispatchEvent(new Event('input', { bubbles: true }));
					athleteLookup.close('selected');
				});
				item.append(button);
				results.append(item);
			}
		} catch {
			if (!controller.signal.aborted) status.textContent = 'WDSF lookup is temporarily unavailable. Try again or open the directory below.';
		}
	};
	form.addEventListener('submit', (event) => {
		event.preventDefault();
		search(form.elements.namedItem('name').value.trim(), 1);
	});
	previous.addEventListener('click', () => search(currentName, currentPage - 1));
	next.addEventListener('click', () => search(currentName, currentPage + 1));
}

const comparison = document.querySelector('[data-couple-comparison]');
if (comparison) {
	const add = comparison.querySelector('[data-comparison-add]');
	const pending = comparison.querySelector('[data-comparison-pending]');
	const competition = comparison.querySelector('select[name="CompetitionId"]');
	const headers = [...comparison.querySelectorAll('th[data-comparison-slot]')];
	const columns = new Map(headers.map(header => [
		header, [...comparison.querySelectorAll(`[data-comparison-slot="${header.dataset.comparisonSlot}"]`)]
	]));
	const updateAdd = () => { add.hidden = !headers.some(header => header.hidden); };
	const showColumn = (header, visible) => {
		for (const cell of columns.get(header)) cell.hidden = !visible;
		updateAdd();
	};
	let hasEdits = false;
	const selectionChanged = () => {
		hasEdits = true;
		pending.hidden = false;
	};
	competition?.addEventListener('change', () => {
		const needsUpdate = competition.value !== competition.dataset.appliedEvent;
		for (const panel of comparison.querySelectorAll('[data-comparison-standings]')) panel.hidden = needsUpdate;
		pending.hidden = !needsUpdate && !hasEdits;
	});
	add.addEventListener('click', () => {
		const header = headers.find(cell => cell.hidden);
		if (!header) return;
		showColumn(header, true);
		header.querySelector('details').open = true;
		(header.querySelector('[data-comparison-standings]:not([hidden]) button') ??
			header.querySelector('.comparison-manual summary') ?? header.querySelector('input')).focus();
	});
	for (const header of headers) {
		const input = header.querySelector('input');
		input.addEventListener('input', selectionChanged);
		const remove = header.querySelector('[data-comparison-remove]');
		if (!remove) continue;
		remove.hidden = false;
		remove.addEventListener('click', () => {
			if (input.value) selectionChanged();
			input.value = '';
			header.querySelector('details').open = false;
			showColumn(header, false);
			add.focus();
		});
	}
	comparison.querySelector('[name="CoverageStart"]').addEventListener('change', selectionChanged);
	updateAdd();

	const body = comparison.querySelector('[data-comparison-judges]');
	const rows = Array.from(body.rows, row => ({
		row,
		name: row.dataset.comparisonJudge,
		count: Number(row.dataset.matchedCount),
		scores: Array.from(row.querySelectorAll('[data-compared-score]'), cell => Number(cell.dataset.comparedScore))
	}));
	const sortButtons = [...comparison.querySelectorAll('[data-comparison-sort]')];
	for (const button of sortButtons) {
		button.addEventListener('click', () => {
			const key = button.dataset.comparisonSort;
			const direction = button.closest('th').getAttribute('aria-sort') === 'descending' ||
				(key === 'name' && !button.closest('th').hasAttribute('aria-sort')) ? 1 : -1;
			rows.sort((left, right) => direction * (key === 'name' ? left.name.localeCompare(right.name) :
				key === 'coverage' ? left.count - right.count : left.scores[key] - right.scores[key]) ||
				left.name.localeCompare(right.name));
			for (const { row } of rows) body.append(row);
			for (const candidate of sortButtons) {
				candidate.closest('th').removeAttribute('aria-sort');
				candidate.querySelector('[aria-hidden]').textContent = '';
			}
			button.closest('th').setAttribute('aria-sort', direction === 1 ? 'ascending' : 'descending');
			button.querySelector('[aria-hidden]').textContent = direction === 1 ? '↑' : '↓';
		});
	}
}

const matrix = document.querySelector('.judge-matrix');
if (matrix) {
		const rows = [...matrix.querySelectorAll('[data-judge-row]')];
		const body = matrix.tBodies[0];
		const summaryHeading = matrix.querySelector('[data-summary-heading]');
		const filterBar = document.querySelector('[data-matrix-filter]');
		const judgeStatus = filterBar?.querySelector('[data-judge-filter-status]');
		const judgeLabel = filterBar?.querySelector('[data-judge-filter-label]');
		const competitionStatus = filterBar?.querySelector('[data-competition-filter-status]');
		const competitionLabel = filterBar?.querySelector('[data-competition-filter-label]');
		const compareLinks = [...document.querySelectorAll('[data-matrix-compare]')]
			.map(link => ({ link, baseUrl: link.href }));
		const judgeButtons = [...matrix.querySelectorAll('[data-judge-filter]')];
		const competitionButtons = [...matrix.querySelectorAll('[data-competition-filter]')];
		const sortButtons = [...document.querySelectorAll('[data-matrix-sort]')];
		const judgeSearch = matrix.querySelector('[data-judge-search]');
		const detailButtons = [...document.querySelectorAll('.cell-detail-button')];
		const detailPopover = document.querySelector('[data-cell-detail-popover]');
		const detailContent = detailPopover?.querySelector('[data-cell-detail-content]');
		const detailCloseButton = detailPopover?.querySelector('[data-cell-detail-close]');
		let activeJudgeRow = null;
		let activeCompetitionId = null;
		let syncMobileCompetition = () => {};
		let activeSort = 'overall';
		let nameSortDirection = 1;
		let pinnedDetailButton = null;
		let openDetailButton = null;
		let detailTimer = null;
		const detailCache = new Map();

		const positionDetail = (button) => {
			if (window.matchMedia('(max-width: 800px)').matches) {
				detailPopover.style.removeProperty('left');
				detailPopover.style.removeProperty('top');
				return;
			}

			const anchor = button.getBoundingClientRect();
			const popover = detailPopover.getBoundingClientRect();
			const left = Math.min(Math.max(12, anchor.left), window.innerWidth - popover.width - 12);
			const below = anchor.bottom + 8;
			const top = below + popover.height <= window.innerHeight - 12
				? below
				: Math.max(12, anchor.top - popover.height - 8);
			detailPopover.style.left = `${left}px`;
			detailPopover.style.top = `${top}px`;
		};

		const closeDetail = (restoreFocus = false) => {
			clearTimeout(detailTimer);
			const buttonToRestore = pinnedDetailButton ?? openDetailButton;
			openDetailButton?.setAttribute('aria-expanded', 'false');
			detailPopover.hidden = true;
			detailPopover.setAttribute('aria-modal', 'false');
			detailContent.replaceChildren();
			document.body.classList.remove('detail-open');
			openDetailButton = null;
			pinnedDetailButton = null;
			if (restoreFocus) buttonToRestore?.focus({ preventScroll: true });
		};

		const showDetail = async (button, pinned = false) => {
			openDetailButton?.setAttribute('aria-expanded', 'false');
			detailContent.textContent = 'Loading details…';
			detailPopover.hidden = false;
			openDetailButton = button;
			pinnedDetailButton = pinned ? button : null;
			button.setAttribute('aria-expanded', 'true');
			detailPopover.setAttribute('aria-modal', String(pinned));
			document.body.classList.toggle('detail-open', pinned);
			positionDetail(button);
			if (pinned) detailCloseButton.focus({ preventScroll: true });

			try {
				const url = button.dataset.detailUrl;
				if (!detailCache.has(url)) {
					detailCache.set(url, fetch(url, { headers: { 'X-Requested-With': 'XMLHttpRequest' } })
						.then((response) => {
							if (!response.ok) throw new Error(`Detail request failed with ${response.status}`);
							return response.text();
						}));
				}
				const html = await detailCache.get(url);
				if (openDetailButton !== button) return;
				detailContent.innerHTML = html;
				positionDetail(button);
			} catch {
				detailCache.delete(button.dataset.detailUrl);
				if (openDetailButton === button) detailContent.textContent = 'Details could not be loaded.';
			}
		};

		const scheduleDetailClose = () => {
			clearTimeout(detailTimer);
			if (!pinnedDetailButton) detailTimer = setTimeout(closeDetail, 120);
		};

		const judgeName = (row) => row.querySelector('[data-judge-filter]').dataset.judgeFilter;
		const sortRows = (valueForRow) => {
			rows
				.sort((left, right) => activeSort === 'name'
					? nameSortDirection * judgeName(left).localeCompare(judgeName(right))
					: valueForRow(right) - valueForRow(left) ||
						judgeName(left).localeCompare(judgeName(right)))
				.forEach((row) => body.appendChild(row));
		};

		const dataValue = (row, key) => row.dataset[key] === '' || row.dataset[key] === undefined
			? Number.NEGATIVE_INFINITY
			: Number(row.dataset[key]);

		const sortValue = (row) => ({
			overall: dataValue(row, 'overallSupport'),
			coverage: dataValue(row, 'coverage')
		})[activeSort];

		const competitionCell = (row, competitionId) => [...row.querySelectorAll('[data-competition-id]')]
			.find((cell) => cell.dataset.competitionId === competitionId);
		const competitionScore = (cell) => cell ? dataValue(cell, 'score') : Number.NEGATIVE_INFINITY;
		const originalSupport = new Map(rows.map(row => [row, row.querySelector('[data-summary-cell]').textContent.trim()]));

		const applyFilters = () => {
			const nameQuery = judgeSearch.value.trim().toLocaleLowerCase();
			matrix.querySelectorAll('[data-competition-id]').forEach((cell) => {
				const hasJudgeValue = !activeJudgeRow || competitionCell(activeJudgeRow, cell.dataset.competitionId)?.hasAttribute('data-score');
				cell.hidden = activeCompetitionId
					? cell.dataset.competitionId !== activeCompetitionId
					: !hasJudgeValue;
			});

			rows.forEach((row) => {
				const selectedCompetitionCell = activeCompetitionId ? competitionCell(row, activeCompetitionId) : null;
				row.hidden = (activeJudgeRow && row !== activeJudgeRow) ||
					(nameQuery && !judgeName(row).toLocaleLowerCase().includes(nameQuery)) ||
					(activeCompetitionId && !selectedCompetitionCell?.hasAttribute('data-score'));
				const summaryCell = row.querySelector('[data-summary-cell]');
				summaryCell.textContent = activeCompetitionId ? selectedCompetitionCell?.dataset.scoreLabel ?? '—' : originalSupport.get(row);
			});

			summaryHeading.textContent = activeCompetitionId ? 'Competition support' : 'Support';
			judgeStatus.hidden = !activeJudgeRow;
			competitionStatus.hidden = !activeCompetitionId;
			filterBar.hidden = !activeJudgeRow && !activeCompetitionId;
			sortRows(activeCompetitionId
				? (row) => competitionScore(competitionCell(row, activeCompetitionId))
				: sortValue);
		};

		const setCompetition = (competitionId) => {
			const button = competitionButtons.find(candidate => candidate.dataset.competitionFilter === competitionId);
			activeCompetitionId = button?.dataset.competitionFilter ?? null;
			competitionButtons.forEach((candidate) => candidate.setAttribute('aria-pressed', String(candidate.dataset.competitionFilter === activeCompetitionId)));
			competitionLabel.textContent = button?.dataset.filterLabel ?? '';
			for (const { link, baseUrl } of compareLinks) {
				const url = new URL(baseUrl);
				if (activeCompetitionId) url.searchParams.set('competitionId', activeCompetitionId);
				link.href = url.href;
				link.hidden = !activeCompetitionId;
			}
			applyFilters();
			syncMobileCompetition(activeCompetitionId ?? '');
		};

		const selectJudge = (button) => {
			const row = button.closest('[data-judge-row]');
			activeJudgeRow = activeJudgeRow === row ? null : row;
			judgeButtons.forEach((candidate) => candidate.setAttribute('aria-pressed', String(candidate.closest('[data-judge-row]') === activeJudgeRow)));
			judgeLabel.textContent = activeJudgeRow ? button.dataset.judgeFilter : '';
			applyFilters();
		};

		competitionButtons.forEach((button) => button.addEventListener('click', () =>
			setCompetition(activeCompetitionId === button.dataset.competitionFilter ? null : button.dataset.competitionFilter)));
		judgeButtons.forEach((button) => button.addEventListener('click', () => selectJudge(button)));
		sortButtons.forEach((button) => button.addEventListener('click', () => {
			if (button.dataset.matrixSort === 'name' && activeSort === 'name') nameSortDirection *= -1;
			activeSort = button.dataset.matrixSort;
			sortButtons.forEach((candidate) => candidate.setAttribute('aria-pressed', String(candidate === button)));
			const nameIndicator = button.querySelector('[aria-hidden="true"]');
			if (nameIndicator && activeSort === 'name') nameIndicator.textContent = nameSortDirection === 1 ? '↑' : '↓';
			applyFilters();
		}));
		judgeSearch.addEventListener('input', applyFilters);
		const hoverCapable = window.matchMedia('(hover: hover) and (pointer: fine)').matches;
		detailButtons.forEach((button) => {
			if (hoverCapable) {
				button.addEventListener('pointerenter', () => {
					clearTimeout(detailTimer);
					if (!pinnedDetailButton) detailTimer = setTimeout(() => showDetail(button), 180);
				});
				button.addEventListener('pointerleave', scheduleDetailClose);
			}
			button.addEventListener('blur', scheduleDetailClose);
			button.addEventListener('click', () => {
				if (pinnedDetailButton === button) {
					closeDetail(true);
					return;
				}
				showDetail(button, true);
			});
		});
		detailPopover?.addEventListener('pointerenter', () => clearTimeout(detailTimer));
		detailPopover?.addEventListener('pointerleave', scheduleDetailClose);
		detailCloseButton?.addEventListener('click', () => closeDetail(true));
		document.addEventListener('pointerdown', (event) => {
			if (pinnedDetailButton && !detailPopover.contains(event.target) && !pinnedDetailButton.contains(event.target)) closeDetail(true);
		});
		document.addEventListener('keydown', (event) => { if (event.key === 'Escape' && openDetailButton) closeDetail(true); });
		window.addEventListener('resize', () => { if (openDetailButton) positionDetail(openDetailButton); });
		filterBar?.querySelector('[data-competition-filter-clear]')?.addEventListener('click', () => setCompetition(null));
		filterBar?.querySelector('[data-judge-filter-clear]')?.addEventListener('click', () => {
			activeJudgeRow = null;
			judgeButtons.forEach((button) => button.setAttribute('aria-pressed', 'false'));
			applyFilters();
		});

		const mobileMatrix = document.querySelector('[data-mobile-matrix]');
		if (mobileMatrix) {
			const cards = [...mobileMatrix.querySelectorAll('[data-mobile-judge-card]')];
			const list = mobileMatrix.querySelector('[data-mobile-judge-list]');
			const search = mobileMatrix.querySelector('[data-mobile-judge-search]');
			const sort = mobileMatrix.querySelector('[data-mobile-matrix-sort]');
			const competitionFilter = mobileMatrix.querySelector('[data-mobile-competition-filter]');
			const competitionSortOption = sort.querySelector('option[value="competition"]');
			const empty = mobileMatrix.querySelector('[data-mobile-matrix-empty]');
			const originalSort = { value: sort.value };
			const originalSummaries = new Map(cards.map((card) => [card, card.querySelector('.mobile-judge-overall').innerHTML]));
			const numberValue = (card, key) => card.dataset[key] === ''
				? Number.NEGATIVE_INFINITY
				: Number(card.dataset[key]);
			const competitionButton = (card, competitionId) => [...card.querySelectorAll('[data-mobile-competition-id]')]
				.find((button) => button.dataset.mobileCompetitionId === competitionId);
			const competitionValue = (card, competitionId) => {
				const value = competitionButton(card, competitionId)?.dataset.score;
				return value ? Number(value) : Number.NEGATIVE_INFINITY;
			};
			const updateCards = () => {
				const query = search.value.trim().toLocaleLowerCase();
				const competitionId = competitionFilter.value;
				cards
					.sort((left, right) => sort.value === 'name'
						? left.dataset.name.localeCompare(right.dataset.name)
						: sort.value === 'competition'
							? competitionValue(right, competitionId) - competitionValue(left, competitionId) ||
								left.dataset.name.localeCompare(right.dataset.name)
						: numberValue(right, sort.value) - numberValue(left, sort.value) ||
							left.dataset.name.localeCompare(right.dataset.name))
					.forEach((card) => {
						const selectedCompetition = competitionId ? competitionButton(card, competitionId) : null;
						card.hidden = (query !== '' && !card.dataset.name.toLocaleLowerCase().includes(query)) ||
							(competitionId !== '' && !selectedCompetition);
						card.querySelectorAll('[data-mobile-competition-id]').forEach((button) => {
							button.hidden = competitionId !== '' && button !== selectedCompetition;
						});
						const summary = card.querySelector('.mobile-judge-overall');
						if (selectedCompetition) {
							const score = document.createElement('strong');
							const detail = document.createElement('small');
							score.textContent = selectedCompetition.dataset.scoreLabel;
							detail.textContent = selectedCompetition.dataset.scoreDetail;
							summary.replaceChildren(score, detail);
						} else {
							summary.innerHTML = originalSummaries.get(card);
						}
						list.appendChild(card);
					});
				empty.textContent = competitionId
					? 'No adjudicators match this competition and name.'
					: 'No adjudicators match this name.';
				empty.hidden = cards.some((card) => !card.hidden);
			};

			cards.forEach((card) => {
				const toggle = card.querySelector('[data-mobile-judge-toggle]');
				const competitions = card.querySelector('[data-mobile-competition-list]');
				toggle.addEventListener('click', () => {
					const expanded = toggle.getAttribute('aria-expanded') === 'true';
					toggle.setAttribute('aria-expanded', String(!expanded));
					competitions.hidden = expanded;
				});
			});
			search.addEventListener('input', updateCards);
			sort.addEventListener('change', updateCards);
			syncMobileCompetition = (competitionId) => {
				competitionFilter.value = competitionId;
				if (competitionFilter.value) {
					if (sort.value !== 'competition') originalSort.value = sort.value;
					competitionSortOption.hidden = false;
					sort.value = 'competition';
				} else {
					competitionSortOption.hidden = true;
					sort.value = originalSort.value;
				}
				updateCards();
			};
			competitionFilter.addEventListener('change', () => setCompetition(competitionFilter.value));
		}
		setCompetition(matrix.dataset.initialCompetition);
	}
