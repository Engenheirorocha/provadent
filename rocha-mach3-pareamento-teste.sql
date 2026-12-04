-- Staging only: grants no access to G-code and never consumes a job.
-- The browser calls rocha_mach3_pair_test() with its normal authenticated session.
-- The PC uses the returned secret with the project publishable key, never a user password.
-- Test plan: signed-out creation denied; device A cannot read B; expiry/revocation denied;
-- pre-pairing and stale jobs ignored; a new job returns its ID only; existing web flow unchanged.
begin;

create table public.rocha_mach3_test_device (
  owner_id uuid primary key references auth.users(id) on delete cascade,
  secret_hash bytea not null unique check (octet_length(secret_hash) = 32),
  paired_at timestamptz not null,
  expires_at timestamptz not null
);

alter table public.rocha_mach3_test_device enable row level security;
revoke all on public.rocha_mach3_test_device from public, anon, authenticated;

create function public.rocha_mach3_pair_test()
returns text
language plpgsql volatile security definer
set search_path = pg_catalog
as $$
declare
  u uuid := auth.uid();
  s text;
  now_at timestamptz := clock_timestamp();
begin
  if u is null then raise exception 'Login required' using errcode = '28000'; end if;
  s := replace(gen_random_uuid()::text, '-', '') ||
       replace(gen_random_uuid()::text, '-', '');
  insert into public.rocha_mach3_test_device(owner_id, secret_hash, paired_at, expires_at)
    values (u, sha256(convert_to(s, 'UTF8')), now_at, now_at + interval '1 day')
    on conflict (owner_id) do update
    set secret_hash = excluded.secret_hash, paired_at = excluded.paired_at,
        expires_at = excluded.expires_at;
  return s;
end;
$$;

create function public.rocha_mach3_unpair_test()
returns void
language plpgsql volatile security definer
set search_path = pg_catalog
as $$
declare u uuid := auth.uid();
begin
  if u is null then raise exception 'Login required' using errcode = '28000'; end if;
  delete from public.rocha_mach3_test_device d where d.owner_id = u;
end;
$$;

create function public.rocha_mach3_probe_test(device_secret text)
returns text
language plpgsql stable security definer
set search_path = pg_catalog
as $$
declare
  u uuid;
  paired timestamptz;
  found_job uuid;
begin
  if device_secret is null or length(device_secret) <> 64
     or device_secret !~ '^[0-9a-f]{64}$' then
    raise exception 'Invalid device' using errcode = '28000';
  end if;
  select d.owner_id, d.paired_at into u, paired
    from public.rocha_mach3_test_device d
   where d.secret_hash = sha256(convert_to(device_secret, 'UTF8'))
     and d.expires_at > statement_timestamp();
  if not found then raise exception 'Invalid device' using errcode = '28000'; end if;

  select t.job_id into found_job from public.rocha_cnc_transfer t
   where t.owner_id = u
     and t.sent_at >= paired
     and t.sent_at > statement_timestamp() - interval '10 minutes'
     and t.sent_at <= statement_timestamp() + interval '1 minute'
   order by t.sent_at desc limit 1;
  return 'ROCHA-MACH3-PROBE-V1:' || coalesce(found_job::text, 'EMPTY');
end;
$$;

revoke all on function public.rocha_mach3_pair_test() from public, anon, authenticated;
revoke all on function public.rocha_mach3_unpair_test() from public, anon, authenticated;
revoke all on function public.rocha_mach3_probe_test(text) from public, anon, authenticated;
grant execute on function public.rocha_mach3_pair_test() to authenticated;
grant execute on function public.rocha_mach3_unpair_test() to authenticated;
grant execute on function public.rocha_mach3_probe_test(text) to anon, authenticated;
commit;
