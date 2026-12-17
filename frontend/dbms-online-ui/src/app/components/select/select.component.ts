import { Component, EventEmitter, HostListener, Input, Output, ElementRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { IconComponent } from '../icon/icon.component';

export interface SelectOption {
  label: string;
  value: any;
  subtitle?: string;
}

@Component({
  selector: 'app-select',
  standalone: true,
  imports: [CommonModule, IconComponent],
  template: `
    <div class="custom-dropdown" [class.open]="isOpen" [class.compact]="compact">
      <button
        type="button"
        class="custom-dropdown-trigger"
        [class.mono]="mono"
        (click)="toggle($event)"
        [attr.aria-expanded]="isOpen"
      >
        @if (icon) {
          <app-icon [name]="icon" [size]="14" class="trigger-leading-icon"></app-icon>
        }
        <span class="trigger-label" [class.is-placeholder]="!selectedOption">
          {{ selectedOption ? selectedOption.label : placeholder }}
        </span>
        <app-icon name="chevron-down" [size]="14" class="trigger-chevron" [class.rotated]="isOpen"></app-icon>
      </button>

      @if (isOpen) {
        <div class="custom-dropdown-menu" (click)="$event.stopPropagation()">
          @for (opt of options; track opt.value) {
            <button
              type="button"
              class="custom-dropdown-option"
              [class.selected]="opt.value === value"
              [class.mono]="mono"
              (click)="select(opt)"
            >
              <span class="option-text">
                <span class="option-label">{{ opt.label }}</span>
                @if (opt.subtitle) {
                  <span class="option-subtitle">{{ opt.subtitle }}</span>
                }
              </span>
              @if (opt.value === value) {
                <app-icon name="check" [size]="14" class="option-check"></app-icon>
              }
            </button>
          } @empty {
            <div class="custom-dropdown-empty">No options</div>
          }
        </div>
      }
    </div>
  `,
  styles: [
    `
      :host {
        display: block;
        width: 100%;
      }

      .custom-dropdown {
        position: relative;
        width: 100%;
      }

      .custom-dropdown-trigger {
        width: 100%;
        height: 36px;
        padding: 0 12px;
        background-color: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        color: #0f172a;
        font-family: var(--font-sans);
        font-size: 13px;
        line-height: 1;
        display: flex;
        align-items: center;
        gap: 8px;
        cursor: pointer;
        text-align: left;
        box-shadow: 0 1px 2px rgba(15, 23, 42, 0.04);
        transition: border-color 150ms cubic-bezier(0.22, 1, 0.36, 1), box-shadow 150ms cubic-bezier(0.22, 1, 0.36, 1), background-color 150ms cubic-bezier(0.22, 1, 0.36, 1);
      }

      .custom-dropdown.compact .custom-dropdown-trigger {
        height: 28px;
        padding: 0 8px;
        font-size: 12px;
        border-radius: 6px;
      }

      .custom-dropdown-trigger.mono {
        font-family: var(--font-mono);
        font-size: 12.5px;
      }

      .custom-dropdown-trigger:hover {
        border-color: #94a3b8;
        background-color: #ffffff;
      }

      .custom-dropdown.open .custom-dropdown-trigger,
      .custom-dropdown-trigger:focus-visible {
        outline: none;
        border-color: #0e7490;
        box-shadow: 0 0 0 3px rgba(14, 116, 144, 0.14);
      }

      .trigger-leading-icon {
        color: #64748b;
        flex-shrink: 0;
      }

      .trigger-label {
        flex: 1;
        min-width: 0;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }

      .trigger-label.is-placeholder {
        color: #64748b;
      }

      .trigger-chevron {
        color: #64748b;
        flex-shrink: 0;
        transition: transform 150ms cubic-bezier(0.22, 1, 0.36, 1);
      }

      .trigger-chevron.rotated {
        transform: rotate(180deg);
        color: #0e7490;
      }

      .custom-dropdown-menu {
        position: absolute;
        top: calc(100% + 4px);
        left: 0;
        right: 0;
        min-width: 100%;
        max-height: 240px;
        overflow-y: auto;
        background-color: #ffffff;
        border: 1px solid #cbd5e1;
        border-radius: 10px;
        box-shadow: 0 12px 28px rgba(15, 23, 42, 0.14), 0 2px 6px rgba(15, 23, 42, 0.06);
        padding: 4px;
        z-index: 2000;
        animation: dropdownIn 140ms cubic-bezier(0.22, 1, 0.36, 1);
      }

      @keyframes dropdownIn {
        from {
          opacity: 0;
          transform: translateY(-4px);
        }
        to {
          opacity: 1;
          transform: translateY(0);
        }
      }

      .custom-dropdown-option {
        width: 100%;
        min-height: 32px;
        padding: 6px 10px;
        border: none;
        border-radius: 6px;
        background: transparent;
        color: #0f172a;
        font-family: var(--font-sans);
        font-size: 13px;
        line-height: 18px;
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        cursor: pointer;
        text-align: left;
        transition: background-color 120ms cubic-bezier(0.22, 1, 0.36, 1), color 120ms cubic-bezier(0.22, 1, 0.36, 1);
      }

      .custom-dropdown-option.mono {
        font-family: var(--font-mono);
        font-size: 12.5px;
      }

      .custom-dropdown-option:hover {
        background-color: #f1f5f9;
        color: #0f172a;
      }

      .custom-dropdown-option.selected {
        background-color: #e0f2fe;
        color: #0e7490;
        font-weight: 500;
      }

      .option-text {
        flex: 1;
        min-width: 0;
        display: flex;
        flex-direction: column;
      }

      .option-label {
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }

      .option-subtitle {
        font-size: 11px;
        color: #64748b;
      }

      .option-check {
        color: #0e7490;
        flex-shrink: 0;
      }

      .custom-dropdown-empty {
        padding: 8px 10px;
        font-size: 12px;
        color: #64748b;
        text-align: center;
      }
    `
  ]
})
export class AppSelectComponent {
  @Input() options: SelectOption[] = [];
  @Input() value: any;
  @Input() placeholder = 'Select option';
  @Input() icon = '';
  @Input() mono = false;
  @Input() compact = false;
  @Output() valueChange = new EventEmitter<any>();

  isOpen = false;

  constructor(private elRef: ElementRef) {}

  get selectedOption(): SelectOption | undefined {
    return this.options.find((o) => o.value === this.value);
  }

  toggle(event: Event): void {
    event.stopPropagation();
    this.isOpen = !this.isOpen;
  }

  select(opt: SelectOption): void {
    this.value = opt.value;
    this.isOpen = false;
    this.valueChange.emit(opt.value);
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: Event): void {
    if (this.isOpen && (!(event.target instanceof Node) || !this.elRef.nativeElement.contains(event.target))) {
      this.isOpen = false;
    }
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.isOpen = false;
  }
}
