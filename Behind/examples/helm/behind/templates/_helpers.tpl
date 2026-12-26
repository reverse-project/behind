{{- define "behind.name" -}}
{{- default .Chart.Name .Values.nameOverride | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{- define "behind.fullname" -}}
{{- if .Values.fullnameOverride -}}
{{- .Values.fullnameOverride | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- $name := default .Chart.Name .Values.nameOverride -}}
{{- if contains $name .Release.Name -}}
{{- .Release.Name | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- printf "%s-%s" .Release.Name $name | trunc 63 | trimSuffix "-" -}}
{{- end -}}
{{- end -}}
{{- end -}}

{{- define "behind.labels" -}}
helm.sh/chart: {{ printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end -}}

{{- define "behind.selectorLabels" -}}
app.kubernetes.io/name: {{ include "behind.name" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end -}}

{{- define "behind.resourceName" -}}
{{- include "behind.fullname" . | trunc 55 | trimSuffix "-" -}}
{{- end -}}

{{- define "behind.suffixedName" -}}
{{- $suffix := printf "-%s" .suffix -}}
{{- $maxPrefix := int (sub 63 (len $suffix)) -}}
{{- $prefix := include "behind.fullname" .root | trunc $maxPrefix | trimSuffix "-" -}}
{{- printf "%s%s" $prefix $suffix -}}
{{- end -}}

{{- define "behind.backendSecretName" -}}
{{- include "behind.suffixedName" (dict "root" . "suffix" "backend") -}}
{{- end -}}

{{- define "behind.postgresqlHost" -}}
{{- if .Values.postgresql.existing.enabled -}}
{{- .Values.postgresql.existing.host -}}
{{- else -}}
{{- include "behind.suffixedName" (dict "root" . "suffix" "postgresql") -}}
{{- end -}}
{{- end -}}

{{- define "behind.valkeyHost" -}}
{{- if .Values.valkey.existing.enabled -}}
{{- .Values.valkey.existing.host -}}
{{- else -}}
{{- include "behind.suffixedName" (dict "root" . "suffix" "valkey") -}}
{{- end -}}
{{- end -}}

{{- define "behind.backendChecksum" -}}
{{- $externalPassword := "" -}}
{{- if and .Values.postgresql.existing.enabled .Values.postgresql.existing.passwordSecret.name -}}
{{- $sourceSecret := lookup "v1" "Secret" .Release.Namespace .Values.postgresql.existing.passwordSecret.name -}}
{{- if and $sourceSecret (hasKey $sourceSecret.data .Values.postgresql.existing.passwordSecret.key) -}}
{{- $externalPassword = index $sourceSecret.data .Values.postgresql.existing.passwordSecret.key -}}
{{- end -}}
{{- end -}}
{{- $externalValkeyPassword := "" -}}
{{- if and .Values.valkey.existing.enabled .Values.valkey.existing.passwordSecret.name -}}
{{- $sourceSecret := lookup "v1" "Secret" .Release.Namespace .Values.valkey.existing.passwordSecret.name -}}
{{- if and $sourceSecret (hasKey $sourceSecret.data .Values.valkey.existing.passwordSecret.key) -}}
{{- $externalValkeyPassword = index $sourceSecret.data .Values.valkey.existing.passwordSecret.key -}}
{{- end -}}
{{- end -}}
{{- dict
  "postgresql" .Values.postgresql
  "valkey" .Values.valkey
  "externalPostgresqlPassword" $externalPassword
  "externalValkeyPassword" $externalValkeyPassword
  | toJson | sha256sum -}}
{{- end -}}
