import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../../environments/environment';
import { DocumentUploadComponent } from './document-upload.component';

describe('DocumentUploadComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [DocumentUploadComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('uploads file, displays detected format, and polls job status', () => {
    const fixture = TestBed.createComponent(DocumentUploadComponent);
    fixture.detectChanges();

    const file = new File(['# Pump Spec'], 'pump.md', { type: 'text/markdown' });
    fixture.componentInstance.uploadFile(file);

    const uploadReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/ingestion/uploads`);
    expect(uploadReq.request.method).toBe('POST');
    uploadReq.flush({
      jobId: 'job-1',
      documentId: 'doc-1',
      fileName: 'pump.md',
      detectedMimeType: 'text/plain',
      declaredExtension: '.md',
      detectedFormat: 'markdown',
      status: 'Completed',
    });

    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('markdown');
    expect(el.textContent).toContain('text/plain');
    expect(el.textContent).toContain('Completed');
  });
});
