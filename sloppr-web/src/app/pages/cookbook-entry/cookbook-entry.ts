import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { CookbooksService } from '../../api/cookbooks/cookbooks.service';
import type { CookbookEntryDTO } from '../../api/model';
import { MarkdownView } from '../../components/markdown-view/markdown-view';

@Component({
  selector: 'app-cookbook-entry',
  imports: [MarkdownView, RouterLink],
  templateUrl: './cookbook-entry.html',
  styleUrl: './cookbook-entry.css',
})
export class CookbookEntry {
  private readonly cookbooks = inject(CookbooksService);
  private readonly route = inject(ActivatedRoute);

  protected readonly entry = signal<CookbookEntryDTO | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);

  constructor() {
    const cookbookId = this.numericId(this.route.snapshot.paramMap.get('cookbookId'));
    const entryId = this.numericId(this.route.snapshot.paramMap.get('entryId'));
    if (cookbookId === null || entryId === null) {
      this.loading.set(false);
      this.error.set('Recipe not found.');
      return;
    }

    this.cookbooks
      .getApiCookbooksCookbookIdEntriesEntryId(cookbookId, entryId, 'application/json')
      .subscribe({
        next: (entry) => {
          this.entry.set(entry);
          this.loading.set(false);
        },
        error: () => {
          this.loading.set(false);
          this.error.set("Couldn't load that recipe.");
        },
      });
  }

  protected difficultyLabel(difficulty: number | string | null | undefined): string | null {
    switch (Number(difficulty)) {
      case 1:
        return 'Easy';
      case 2:
        return 'Medium';
      case 3:
        return 'Hard';
      default:
        return null;
    }
  }

  protected print(): void {
    window.print();
  }

  private numericId(value: string | null): number | null {
    if (value === null || value === '') {
      return null;
    }

    const id = Number(value);
    return Number.isInteger(id) && id > 0 ? id : null;
  }
}
