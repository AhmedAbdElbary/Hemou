import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ApiContractDetailDto, ApiContractPageDto, ListApiContractsParams } from './contracts.models';

@Injectable({
  providedIn: 'root',
})
export class ContractsApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/contracts`;

  listContracts(request: ListApiContractsParams = {}): Observable<ApiContractPageDto> {
    let params = new HttpParams();
    if (request.page !== undefined) {
      params = params.set('page', request.page);
    }
    if (request.pageSize !== undefined) {
      params = params.set('pageSize', request.pageSize);
    }
    if (request.kind) {
      params = params.set('kind', request.kind);
    }
    if (request.repositoryId) {
      params = params.set('repositoryId', request.repositoryId);
    }
    if (request.path) {
      params = params.set('path', request.path);
    }
    return this.http.get<ApiContractPageDto>(this.baseUrl, { params });
  }

  getContract(id: string): Observable<ApiContractDetailDto> {
    return this.http.get<ApiContractDetailDto>(`${this.baseUrl}/${encodeURIComponent(id)}`);
  }
}
