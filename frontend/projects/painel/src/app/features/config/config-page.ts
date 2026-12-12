import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { HttpClient, httpResource } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { API, ConfigFunil, mensagemDeErro } from '../../core/api';
import { ConexaoWhatsAppComponent } from './conexao-whatsapp';
import { ConfigFreteComponent } from './config-frete';
import { Auth } from '../../core/auth';
import { ConfigCartaoComponent } from './config-cartao';
import { ConfigWhatsAppOficialComponent } from './config-whatsapp-oficial';
import { ConfigPixComponent } from './config-pix';
import { ConfigIAComponent } from './config-ia';
import { ConfigWhatsAppComponent } from './config-whatsapp';
import { ConfigPrimeirosPassosComponent } from './config-primeiros-passos';

/** Prazos do funil e respostas prontas. Mudar um prazo é editar aqui, não fazer deploy. */
@Component({
  selector: 'app-config-page',
  imports: [ConfigPrimeirosPassosComponent, ConfigIAComponent, ConexaoWhatsAppComponent, ConfigWhatsAppComponent, ConfigFreteComponent, ConfigPixComponent, ConfigCartaoComponent, ConfigWhatsAppOficialComponent, ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule, MatProgressBarModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './config-page.html',
  styleUrl: './config-page.scss',
})
export class ConfigPage {
  private readonly http = inject(HttpClient);
  protected readonly auth = inject(Auth);
  private readonly snack = inject(MatSnackBar);

  protected readonly config = httpResource<ConfigFunil>(() => `${API}/config/funil`);
  protected readonly salvando = signal(false);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    horasAteFollowup: [2, [Validators.required, Validators.min(1), Validators.max(72)]],
    horasFollowup1: [20, [Validators.required, Validators.min(1), Validators.max(23)]],
    diasFollowup2: [3, [Validators.required, Validators.min(1), Validators.max(30)]],
    horasAtePerdido: [24, [Validators.required, Validators.min(1), Validators.max(168)]],
    textoFollowup1: ['', Validators.required],
    textoFollowup2: ['', Validators.required],
    textoFrete: ['', Validators.required],
    textoChamarVendedor: ['', Validators.required],
  });

  constructor() {
    effect(() => {
      const c = this.config.value();
      if (c) this.form.reset(c);
    });
    // Volta do botão "Conectar Mercado Pago".
    const q = inject(ActivatedRoute).snapshot.queryParamMap;
    const mp = q.get('mercadopago');
    if (mp) {
      this.snack.open(
        mp === 'conectado' ? 'Mercado Pago conectado. As próximas cobranças já saem com o link do cartão.' : q.get('motivo') || 'Não deu para conectar o Mercado Pago.',
        'OK',
        { duration: 8000 },
      );
      inject(Router).navigate([], { queryParams: {}, replaceUrl: true });
    }
  }

  protected async salvar(): Promise<void> {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.salvando.set(true);
    try {
      const v = this.form.getRawValue();
      await firstValueFrom(
        this.http.put(`${API}/config/funil`, {
          ...v,
          horasAteFollowup: Number(v.horasAteFollowup),
          horasFollowup1: Number(v.horasFollowup1),
          diasFollowup2: Number(v.diasFollowup2),
          horasAtePerdido: Number(v.horasAtePerdido),
        }),
      );
      this.form.markAsPristine();
      this.snack.open('Configuração salva.', undefined, { duration: 3000 });
    } catch (e) {
      this.snack.open(mensagemDeErro(e), 'OK', { duration: 6000 });
    } finally {
      this.salvando.set(false);
    }
  }
}
