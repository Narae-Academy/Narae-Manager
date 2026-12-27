CREATE TABLE IF NOT EXISTS courses(
 id INTEGER PRIMARY KEY AUTOINCREMENT, year INTEGER NOT NULL, institution TEXT NOT NULL,
 name TEXT NOT NULL, course_code TEXT NOT NULL DEFAULT '', round_no INTEGER NOT NULL,
 start_date TEXT NOT NULL, end_date TEXT NOT NULL, weekdays TEXT NOT NULL,
 start_time TEXT NOT NULL, end_time TEXT NOT NULL, remote_type TEXT NOT NULL,
 time_type TEXT NOT NULL, category TEXT NOT NULL,
 UNIQUE(year,institution,name,round_no));
CREATE TABLE IF NOT EXISTS teacher_codes(
 id INTEGER PRIMARY KEY AUTOINCREMENT, course_id INTEGER NOT NULL,
 teacher_name TEXT NOT NULL, teacher_code TEXT NOT NULL, is_default INTEGER NOT NULL DEFAULT 0,
 FOREIGN KEY(course_id) REFERENCES courses(id) ON DELETE CASCADE);
CREATE TABLE IF NOT EXISTS room_codes(
 id INTEGER PRIMARY KEY AUTOINCREMENT, course_id INTEGER NOT NULL,
 room_name TEXT NOT NULL, room_code TEXT NOT NULL, is_default INTEGER NOT NULL DEFAULT 0,
 FOREIGN KEY(course_id) REFERENCES courses(id) ON DELETE CASCADE);
CREATE TABLE IF NOT EXISTS subject_codes(
 id INTEGER PRIMARY KEY AUTOINCREMENT, course_id INTEGER NOT NULL, sort_order INTEGER NOT NULL,
 subject_name TEXT NOT NULL, subject_code TEXT NOT NULL, allocated_hours INTEGER NOT NULL,
 teacher_code_id INTEGER NOT NULL, room_code_id INTEGER NOT NULL,
 FOREIGN KEY(course_id) REFERENCES courses(id) ON DELETE CASCADE,
 FOREIGN KEY(teacher_code_id) REFERENCES teacher_codes(id),
 FOREIGN KEY(room_code_id) REFERENCES room_codes(id));
INSERT INTO courses(id,year,institution,name,course_code,round_no,start_date,end_date,weekdays,start_time,end_time,remote_type,time_type,category) VALUES(101,2026,'기존기관','기존과정','0001',1,'2026-12-24','2026-12-31','0,1,2,3,4','1400','1800','14','1','ITQ');
INSERT INTO teacher_codes(id,course_id,teacher_name,teacher_code,is_default) VALUES(201,101,'기존강사','0002',1);
INSERT INTO room_codes(id,course_id,room_name,room_code,is_default) VALUES(301,101,'기존강의실','0003',1);
INSERT INTO subject_codes(id,course_id,sort_order,subject_name,subject_code,allocated_hours,teacher_code_id,room_code_id) VALUES(401,101,1,'기존과목','0004',20,201,301);
