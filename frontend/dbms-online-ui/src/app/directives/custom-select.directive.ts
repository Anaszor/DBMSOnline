import {
  AfterViewInit,
  Directive,
  DoCheck,
  ElementRef,
  NgZone,
  OnDestroy,
  Renderer2
} from '@angular/core';

@Directive({
  selector: 'select',
  standalone: true
})
export class CustomSelectDirective implements AfterViewInit, DoCheck, OnDestroy {
  private static activeInstance: CustomSelectDirective | null = null;

  private wrapperEl!: HTMLElement;
  private triggerEl!: HTMLButtonElement;
  private labelEl!: HTMLElement;
  private chevronEl!: HTMLElement;
  private menuEl: HTMLElement | null = null;

  private isOpen = false;
  private lastLabel = '';
  private lastDisabled = false;
  private unlistenFns: (() => void)[] = [];

  constructor(
    private elRef: ElementRef<HTMLSelectElement>,
    private renderer: Renderer2,
    private ngZone: NgZone
  ) {}

  ngAfterViewInit(): void {
    const selectEl = this.elRef.nativeElement;
    const parent = selectEl.parentNode;
    if (!parent) return;

    const isCompact = !!selectEl.closest('.powerbi-container');
    const isMono = selectEl.classList.contains('mono');

    // Create wrapper positioned cleanly in place of <select>
    this.wrapperEl = this.renderer.createElement('div');
    this.renderer.addClass(this.wrapperEl, 'cs-wrapper');
    if (isCompact) this.renderer.addClass(this.wrapperEl, 'cs-compact');

    // Preserve flex / width layout rules from original <select>
    if (selectEl.style.flex) this.renderer.setStyle(this.wrapperEl, 'flex', selectEl.style.flex);
    if (selectEl.style.minWidth) this.renderer.setStyle(this.wrapperEl, 'minWidth', selectEl.style.minWidth);
    if (selectEl.style.maxWidth) this.renderer.setStyle(this.wrapperEl, 'maxWidth', selectEl.style.maxWidth);
    if (selectEl.style.width && selectEl.style.width !== '100%') {
      this.renderer.setStyle(this.wrapperEl, 'width', selectEl.style.width);
    }

    // Build custom trigger button
    this.triggerEl = this.renderer.createElement('button');
    this.renderer.setAttribute(this.triggerEl, 'type', 'button');
    this.renderer.addClass(this.triggerEl, 'cs-trigger');
    if (isMono) this.renderer.addClass(this.triggerEl, 'mono');

    this.labelEl = this.renderer.createElement('span');
    this.renderer.addClass(this.labelEl, 'cs-label');

    this.chevronEl = this.renderer.createElement('span');
    this.renderer.addClass(this.chevronEl, 'cs-chevron');
    this.chevronEl.innerHTML =
      '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><polyline points="6 9 12 15 18 9"/></svg>';

    this.renderer.appendChild(this.triggerEl, this.labelEl);
    this.renderer.appendChild(this.triggerEl, this.chevronEl);
    this.renderer.appendChild(this.wrapperEl, this.triggerEl);

    // Insert wrapper right before <select> and hide native <select>
    this.renderer.insertBefore(parent, this.wrapperEl, selectEl);
    this.renderer.setStyle(selectEl, 'display', 'none');

    // Trigger interactions
    this.unlistenFns.push(
      this.renderer.listen(this.triggerEl, 'click', (e: Event) => {
        e.stopPropagation();
        if (selectEl.disabled) return;
        if (this.isOpen) {
          this.closeMenu();
        } else {
          this.openMenu();
        }
      })
    );

    this.unlistenFns.push(
      this.renderer.listen(this.triggerEl, 'keydown', (e: KeyboardEvent) => {
        if (selectEl.disabled) return;
        if (e.key === 'Escape' && this.isOpen) {
          e.preventDefault();
          this.closeMenu();
        } else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
          e.preventDefault();
          const len = selectEl.options.length;
          if (len === 0) return;
          const delta = e.key === 'ArrowDown' ? 1 : -1;
          const next = Math.max(0, Math.min(len - 1, selectEl.selectedIndex + delta));
          if (next !== selectEl.selectedIndex) {
            this.selectIndex(next);
          }
        } else if ((e.key === 'Enter' || e.key === ' ') && !this.isOpen) {
          e.preventDefault();
          this.openMenu();
        }
      })
    );

    this.syncTriggerFromSelect();
  }

  ngDoCheck(): void {
    if (this.triggerEl) {
      this.syncTriggerFromSelect();
    }
  }

  private syncTriggerFromSelect(): void {
    const selectEl = this.elRef.nativeElement;
    const selectedOpt = selectEl.selectedIndex >= 0 ? selectEl.options[selectEl.selectedIndex] : null;
    const text = selectedOpt ? (selectedOpt.textContent || '').trim() : '';
    const disabled = !!selectEl.disabled;

    if (text !== this.lastLabel) {
      this.lastLabel = text;
      this.labelEl.textContent = text || 'Select';
    }
    if (disabled !== this.lastDisabled) {
      this.lastDisabled = disabled;
      this.triggerEl.disabled = disabled;
      if (disabled) {
        this.renderer.addClass(this.wrapperEl, 'cs-disabled');
        if (this.isOpen) this.closeMenu();
      } else {
        this.renderer.removeClass(this.wrapperEl, 'cs-disabled');
      }
    }
  }

  private openMenu(): void {
    if (CustomSelectDirective.activeInstance && CustomSelectDirective.activeInstance !== this) {
      CustomSelectDirective.activeInstance.closeMenu();
    }

    const selectEl = this.elRef.nativeElement;
    const isMono = selectEl.classList.contains('mono');
    const rect = this.triggerEl.getBoundingClientRect();

    this.menuEl = this.renderer.createElement('div');
    this.renderer.addClass(this.menuEl, 'cs-menu');
    if (isMono) this.renderer.addClass(this.menuEl, 'mono');

    const options = Array.from(selectEl.options);
    if (options.length === 0) {
      const empty = this.renderer.createElement('div');
      this.renderer.addClass(empty, 'cs-empty');
      empty.textContent = 'No options';
      this.renderer.appendChild(this.menuEl, empty);
    } else {
      options.forEach((opt, idx) => {
        const item = this.renderer.createElement('button');
        this.renderer.setAttribute(item, 'type', 'button');
        this.renderer.addClass(item, 'cs-option');
        if (idx === selectEl.selectedIndex) {
          this.renderer.addClass(item, 'selected');
        }
        if (opt.disabled) {
          item.disabled = true;
        }

        const txtSpan = this.renderer.createElement('span');
        this.renderer.addClass(txtSpan, 'cs-option-label');
        txtSpan.textContent = (opt.textContent || '').trim();
        this.renderer.appendChild(item, txtSpan);

        if (idx === selectEl.selectedIndex) {
          const check = this.renderer.createElement('span');
          this.renderer.addClass(check, 'cs-option-check');
          check.innerHTML =
            '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polyline points="20 6 9 17 4 12"/></svg>';
          this.renderer.appendChild(item, check);
        }

        this.renderer.listen(item, 'click', (ev: Event) => {
          ev.stopPropagation();
          this.ngZone.run(() => {
            this.selectIndex(idx);
            this.closeMenu();
          });
        });

        this.renderer.appendChild(this.menuEl, item);
      });
    }

    // Position fixed in viewport (flips upward if near bottom edge)
    const menuWidth = Math.max(rect.width, 148);
    const estHeight = Math.min(248, Math.max(44, options.length * 34 + 10));
    const spaceBelow = window.innerHeight - rect.bottom - 8;
    const openUp = spaceBelow < estHeight && rect.top > estHeight + 12;

    const left = Math.min(rect.left, window.innerWidth - menuWidth - 8);
    this.renderer.setStyle(this.menuEl, 'left', `${Math.max(8, left)}px`);
    this.renderer.setStyle(this.menuEl, 'minWidth', `${menuWidth}px`);
    this.renderer.setStyle(this.menuEl, 'maxWidth', `${Math.max(menuWidth, 340)}px`);

    if (openUp) {
      this.renderer.setStyle(this.menuEl, 'bottom', `${window.innerHeight - rect.top + 4}px`);
    } else {
      this.renderer.setStyle(this.menuEl, 'top', `${rect.bottom + 4}px`);
    }

    this.renderer.appendChild(document.body, this.menuEl);
    this.renderer.addClass(this.wrapperEl, 'cs-open');
    this.isOpen = true;
    CustomSelectDirective.activeInstance = this;

    // Attach global close listeners on next tick
    setTimeout(() => {
      if (!this.isOpen) return;
      const onDocClick = (ev: Event) => {
        const target = ev.target;
        if (!(target instanceof Node)) {
          this.closeMenu();
          return;
        }
        if (
          this.menuEl &&
          !this.menuEl.contains(target) &&
          !this.wrapperEl.contains(target)
        ) {
          this.closeMenu();
        }
      };
      const onEsc = (ev: KeyboardEvent) => {
        if (ev.key === 'Escape') this.closeMenu();
      };
      const onScroll = (ev: Event) => {
        if (this.menuEl && ev.target instanceof Node && this.menuEl.contains(ev.target)) return;
        this.closeMenu();
      };

      document.addEventListener('click', onDocClick, true);
      document.addEventListener('keydown', onEsc, true);
      window.addEventListener('scroll', onScroll, true);
      window.addEventListener('resize', onScroll);

      (this.menuEl as any).__cleanup = () => {
        document.removeEventListener('click', onDocClick, true);
        document.removeEventListener('keydown', onEsc, true);
        window.removeEventListener('scroll', onScroll, true);
        window.removeEventListener('resize', onScroll);
      };
    }, 0);
  }

  private selectIndex(idx: number): void {
    const selectEl = this.elRef.nativeElement;
    selectEl.selectedIndex = idx;
    selectEl.dispatchEvent(new Event('change', { bubbles: true }));
    this.syncTriggerFromSelect();
  }

  private closeMenu(): void {
    if (this.menuEl) {
      if ((this.menuEl as any).__cleanup) {
        (this.menuEl as any).__cleanup();
      }
      if (this.menuEl.parentNode) {
        this.menuEl.parentNode.removeChild(this.menuEl);
      }
      this.menuEl = null;
    }
    if (this.wrapperEl) {
      this.renderer.removeClass(this.wrapperEl, 'cs-open');
    }
    this.isOpen = false;
    if (CustomSelectDirective.activeInstance === this) {
      CustomSelectDirective.activeInstance = null;
    }
  }

  ngOnDestroy(): void {
    this.closeMenu();
    this.unlistenFns.forEach((fn) => fn());
    this.unlistenFns = [];
    if (this.wrapperEl && this.wrapperEl.parentNode) {
      this.wrapperEl.parentNode.removeChild(this.wrapperEl);
    }
  }
}
