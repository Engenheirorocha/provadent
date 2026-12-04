-- Run only on a disposable Postgres database, before any live use.
-- psql -X -v ON_ERROR_STOP=1 -f rocha-mach3-pareamento-regressao.sql
create role anon;
create role authenticated;
create schema auth;
create table auth.users(id uuid primary key);
create function auth.uid() returns uuid language sql stable as
  $$ select nullif(current_setting('request.jwt.claim.sub', true), '')::uuid $$;
create table public.rocha_cnc_transfer(
  owner_id uuid primary key, job_id uuid not null,
  sent_at timestamptz not null, tap text not null
);
\ir rocha-mach3-pareamento-teste.sql
insert into auth.users values ('aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'), ('bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb');
do $$
declare
  dev text;
  dev2 text;
  expected text := 'ROCHA-MACH3-PROBE-V1:11111111-1111-4111-8111-111111111111';
  a uuid := 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
  b uuid := 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb';
begin
  if has_function_privilege('anon','public.rocha_mach3_pair_test()','EXECUTE')
     or has_table_privilege('anon','public.rocha_mach3_test_device','SELECT')
     or has_table_privilege('authenticated','public.rocha_mach3_test_device','SELECT')
  then raise exception 'unintended privilege'; end if;
  perform set_config('request.jwt.claim.sub', a::text, true);
  dev := public.rocha_mach3_pair_test();
  insert into public.rocha_cnc_transfer values
    (b, '22222222-2222-4222-8222-222222222222', statement_timestamp(), 'B_CONTENT'),
    (a, '11111111-1111-4111-8111-111111111111', statement_timestamp()-interval '11 minutes', 'A_CONTENT');
  if public.rocha_mach3_probe_test(dev) is distinct from 'ROCHA-MACH3-PROBE-V1:EMPTY'
  then raise exception 'stale or foreign job leaked'; end if;
  -- Same DO statement: use a timestamp just beyond the pairing clock sample.
  update public.rocha_cnc_transfer set sent_at=clock_timestamp()+interval '1 second' where owner_id=a;
  if public.rocha_mach3_probe_test(dev) is distinct from expected then raise exception 'new job not returned'; end if;
  dev2 := public.rocha_mach3_pair_test();
  begin
    perform public.rocha_mach3_probe_test(dev);
    raise exception 'rotated code accepted';
  exception when invalid_authorization_specification then null;
  end;
  perform public.rocha_mach3_unpair_test();
  begin
    perform public.rocha_mach3_probe_test(dev2);
    raise exception 'revoked code accepted';
  exception when invalid_authorization_specification then null;
  end;
  dev2 := public.rocha_mach3_pair_test();
  update public.rocha_mach3_test_device set expires_at=statement_timestamp()-interval '1 second' where owner_id=a;
  begin
    perform public.rocha_mach3_probe_test(dev2);
    raise exception 'expired code accepted';
  exception when invalid_authorization_specification then null;
  end;
end;
$$;
